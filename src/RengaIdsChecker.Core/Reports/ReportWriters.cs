using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Xml;
using RengaIdsChecker.Core.Engine;
using RengaIdsChecker.Core.Ids;

namespace RengaIdsChecker.Core.Reports;

/// <summary>Общие сведения о прогоне для заголовков отчётов (отпечаток для воспроизводимости).</summary>
public static class RunInfo
{
    public static List<(string Key, string Value)> Fingerprint(CheckRun run)
    {
        var doc = run.Ids.Document;
        var list = new List<(string, string)>
        {
            ("Дата проверки", run.StartedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)),
            ("Режим", run.Model.IsPrediction ? "Предпроверка в Renga (прогноз экспорта IFC)" : "Проверка IFC"),
            ("Модель", run.Model.Description),
            ("IDS", doc is null ? "нет" : $"{doc.Title} ({Path.GetFileName(doc.SourcePath ?? string.Empty)})"),
            ("IDS SHA-256", doc?.Sha256 ?? "нет"),
            ("Движок", $"{run.EngineName} {run.EngineVersion}"),
            ("Длительность, с", run.Duration.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture)),
            ("Итог", ReportBuilder.StatusText(run.Overall)),
        };
        foreach (var kv in run.Model.Fingerprint.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            list.Add((kv.Key, kv.Value));
        }

        return list;
    }
}

public static class JsonReport
{
    public static void Write(CheckRun run, string path)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        };
        var dto = new
        {
            format = "renga-ids-checker-report/1",
            fingerprint = RunInfo.Fingerprint(run).ToDictionary(x => x.Key, x => x.Value),
            overall = run.Overall.ToString(),
            prediction = run.Model.IsPrediction,
            idsDiagnostics = run.Ids.Diagnostics.Select(d => new { severity = d.Severity.ToString(), kind = d.Kind.ToString(), d.Message, d.Line, d.SpecificationIndex }),
            specifications = run.Specifications.Select(s => new
            {
                index = s.Specification.Index,
                name = s.Specification.DisplayName,
                cardinality = s.Specification.Cardinality.ToString(),
                status = s.Status.ToString(),
                applicable = s.ApplicableCount,
                objectsOfClass = s.ObjectsOfClass,
                passed = s.ObjectsPassed,
                checks = new
                {
                    total = s.ChecksTotal,
                    pass = s.Count(CheckStatus.Pass),
                    fail = s.Count(CheckStatus.Fail),
                    warning = s.Count(CheckStatus.Warning),
                    skipped = s.Count(CheckStatus.Skipped),
                    unsupported = s.Count(CheckStatus.Unsupported),
                    error = s.Count(CheckStatus.Error),
                },
                notes = s.Notes,
                results = s.Objects.Select(o => new
                {
                    id = o.Object.Id,
                    key = o.Object.Key,
                    name = o.Object.Name,
                    type = o.Object.NativeType,
                    group = o.Object.GroupDisplay,
                    ifcClass = o.Object.IfcClass,
                    status = o.Status.ToString(),
                    checks = o.Checks.Where(c => c.Status != CheckStatus.Pass).Select(c => new
                    {
                        requirement = c.RequirementIndex,
                        status = c.Status.ToString(),
                        issue = c.Issue.ToString(),
                        target = c.Target,
                        source = c.Source,
                        expected = c.Expected,
                        actual = c.Actual,
                        message = c.Message,
                    }),
                }),
            }),
        };
        File.WriteAllText(path, JsonSerializer.Serialize(dto, options), new UTF8Encoding(false));
    }
}

public static class CsvReport
{
    /// <summary>CSV с разделителем «;» и BOM (открывается в Excel с русской локалью).</summary>
    public static void Write(CheckRun run, string path, bool includePassed = false)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', new[] { "Спецификация", "Статус", "ElementId", "UniqueId", "Имя", "Тип Renga", "Группа", "Класс IFC", "Требование", "Свойство IFC", "Источник", "Ожидалось", "Факт", "Сообщение" }.Select(Esc)));
        foreach (var r in ReportBuilder.Rows(run).Where(r => includePassed || r.Status != CheckStatus.Pass))
        {
            sb.AppendLine(string.Join(';', new[]
            {
                r.Specification, ReportBuilder.StatusText(r.Status), r.ObjectId.ToString(CultureInfo.InvariantCulture), r.ObjectKey, r.ObjectName, r.NativeType,
                r.GroupDisplay, r.IfcClass ?? string.Empty, r.Requirement, r.Target ?? string.Empty, r.Source ?? string.Empty, r.Expected ?? string.Empty,
                r.Actual ?? string.Empty, r.Message,
            }.Select(Esc)));
        }

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    private static string Esc(string s) => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : s;
}

public static class HtmlReport
{
    public static void Write(CheckRun run, string path, int maxRowsPerGroup = 50)
    {
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang=\"ru\"><head><meta charset=\"utf-8\"><title>Отчёт IDS: ")
          .Append(E(run.Ids.Document?.Title ?? "IDS")).Append("</title><style>")
          .Append("body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#1b1f24}h1{font-size:22px}h2{font-size:17px;margin-top:28px}")
          .Append("table{border-collapse:collapse;width:100%;font-size:13px}th,td{border:1px solid #d6d9de;padding:4px 8px;text-align:left;vertical-align:top}")
          .Append("th{background:#f3f5f8}.Fail,.Нарушено{color:#b42318;font-weight:600}.Pass,.Выполнено{color:#067647}.Warning{color:#b54708}")
          .Append(".badge{display:inline-block;padding:1px 8px;border-radius:10px;background:#eef1f5;margin-right:6px}")
          .Append("details{margin:6px 0;border:1px solid #e3e6ea;border-radius:6px;padding:6px 10px}summary{cursor:pointer}")
          .Append(".note{color:#5b6370;font-size:12px}.pred{background:#fff7e6;border:1px solid #f5d18b;padding:8px 12px;border-radius:6px}")
          .Append("</style></head><body>");
        sb.Append("<h1>Проверка по IDS: ").Append(E(run.Ids.Document?.Title ?? string.Empty)).Append("</h1>");
        if (run.Model.IsPrediction)
        {
            sb.Append("<p class=\"pred\">Предпроверка в Renga: свойства IFC получены <b>прогнозом экспорта</b> по файлам сопоставления. ")
              .Append("Итог не заменяет проверку готового IFC-файла.</p>");
        }

        sb.Append("<table>");
        foreach (var (k, v) in RunInfo.Fingerprint(run))
        {
            sb.Append("<tr><th>").Append(E(k)).Append("</th><td>").Append(E(v)).Append("</td></tr>");
        }

        sb.Append("</table>");

        var diags = run.Ids.Diagnostics;
        if (diags.Count > 0)
        {
            sb.Append("<h2>Замечания к IDS-файлу</h2><table><tr><th>Важность</th><th>Вид</th><th>Строка</th><th>Сообщение</th></tr>");
            foreach (var d in diags)
            {
                sb.Append("<tr><td>").Append(d.Severity).Append("</td><td>").Append(d.Kind).Append("</td><td>").Append(d.Line?.ToString(CultureInfo.InvariantCulture) ?? string.Empty)
                  .Append("</td><td>").Append(E(d.Message)).Append("</td></tr>");
            }

            sb.Append("</table>");
        }

        sb.Append("<h2>Сводка по спецификациям</h2><table><tr><th>#</th><th>Спецификация</th><th>Итог</th><th>Применимо</th><th>Объектов прошло</th>")
          .Append("<th>Проверок</th><th>OK</th><th>Ошибки</th><th>Предупр.</th><th>Пропущено</th><th>Не поддерж.</th></tr>");
        foreach (var s in run.Specifications)
        {
            var st = ReportBuilder.StatusText(s.Status);
            sb.Append("<tr><td>").Append(s.Specification.Index + 1).Append("</td><td>").Append(E(s.Specification.DisplayName)).Append("</td><td class=\"").Append(st).Append("\">")
              .Append(E(st)).Append("</td><td>").Append(s.ApplicableCount).Append("</td><td>").Append(s.ObjectsPassed).Append("</td><td>").Append(s.ChecksTotal)
              .Append("</td><td>").Append(s.Count(CheckStatus.Pass)).Append("</td><td>").Append(s.Count(CheckStatus.Fail)).Append("</td><td>").Append(s.Count(CheckStatus.Warning))
              .Append("</td><td>").Append(s.Count(CheckStatus.Skipped)).Append("</td><td>").Append(s.Count(CheckStatus.Unsupported) + s.Count(CheckStatus.Error)).Append("</td></tr>");
        }

        sb.Append("</table>");

        var groups = ReportBuilder.Groups(run, s => s != CheckStatus.Pass);
        foreach (var spec in run.Specifications)
        {
            var specGroups = groups.Where(g => g.SpecIndex == spec.Specification.Index).ToList();
            sb.Append("<h2>").Append(spec.Specification.Index + 1).Append(". ").Append(E(spec.Specification.DisplayName)).Append(": <span class=\"")
              .Append(ReportBuilder.StatusText(spec.Status)).Append("\">").Append(E(ReportBuilder.StatusText(spec.Status))).Append("</span></h2>");
            foreach (var n in spec.Notes)
            {
                sb.Append("<p class=\"note\">").Append(E(n)).Append("</p>");
            }

            foreach (var g in specGroups)
            {
                sb.Append("<details><summary><span class=\"badge ").Append(g.Status).Append("\">").Append(E(ReportBuilder.StatusText(g.Status))).Append("</span>")
                  .Append(E(g.GroupDisplay)).Append(", объектов: ").Append(g.ObjectIds.Count).Append(". ").Append(E(g.Messages.FirstOrDefault() ?? string.Empty))
                  .Append("</summary><p>").Append(string.Join("<br>", g.Messages.Select(E))).Append("</p><table><tr><th>ElementId</th><th>UniqueId</th><th>Имя</th><th>Свойство IFC</th><th>Факт</th></tr>");
                foreach (var r in g.Rows.Take(maxRowsPerGroup))
                {
                    sb.Append("<tr><td>").Append(r.ObjectId).Append("</td><td>").Append(E(r.ObjectKey)).Append("</td><td>").Append(E(r.ObjectName)).Append("</td><td>")
                      .Append(E(r.Target ?? string.Empty)).Append("</td><td>").Append(E(r.Actual ?? string.Empty)).Append("</td></tr>");
                }

                if (g.Rows.Count > maxRowsPerGroup)
                {
                    sb.Append("<tr><td colspan=\"5\" class=\"note\">… ещё ").Append(g.Rows.Count - maxRowsPerGroup).Append(" строк, полный список в XLSX / CSV</td></tr>");
                }

                sb.Append("</table></details>");
            }
        }

        sb.Append("</body></html>");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static string E(string s) => WebUtility.HtmlEncode(s);
}

/// <summary>XLSX без сторонних библиотек (SpreadsheetML): лист «Сводка» и по листу на спецификацию.</summary>
public static class XlsxReport
{
    public static void Write(CheckRun run, string path)
    {
        var sheets = new List<(string Name, List<List<(string Text, int Style)>> Rows)>();

        var summary = new List<List<(string, int)>>
        {
            new() { (run.Ids.Document?.Title ?? "IDS", 1) },
        };
        foreach (var (k, v) in RunInfo.Fingerprint(run))
        {
            summary.Add(new() { (k, 1), (v, 0) });
        }

        summary.Add(new());
        summary.Add(new[] { "Спецификация", "Класс IFC", "Итог", "% объектов прошло", "Объектов прошло", "Применимо", "Проверок", "OK", "Ошибки", "Предупреждения", "Пропущено", "Не поддерживается" }
            .Select(h => (h, 1)).ToList());
        foreach (var s in run.Specifications)
        {
            var cls = string.Join("/", s.Specification.Applicability.OfType<EntityFacet>().Select(e => e.Name.SimpleValue ?? e.Name.ToString()));
            var pct = s.ApplicableCount == 0 ? "нет данных" : (100.0 * s.ObjectsPassed / s.ApplicableCount).ToString("0", CultureInfo.InvariantCulture) + "%";
            var style = s.Status switch { SpecStatus.Fail or SpecStatus.InvalidIds => 2, SpecStatus.Pass => 3, SpecStatus.NotApplicable or SpecStatus.Skipped => 0, _ => 4 };
            summary.Add(new()
            {
                (s.Specification.DisplayName, style), (cls, 0), (ReportBuilder.StatusText(s.Status), style), (pct, 0),
                (s.ObjectsPassed.ToString(CultureInfo.InvariantCulture), 0), (s.ApplicableCount.ToString(CultureInfo.InvariantCulture), 0),
                (s.ChecksTotal.ToString(CultureInfo.InvariantCulture), 0), (s.Count(CheckStatus.Pass).ToString(CultureInfo.InvariantCulture), 0),
                (s.Count(CheckStatus.Fail).ToString(CultureInfo.InvariantCulture), 0), (s.Count(CheckStatus.Warning).ToString(CultureInfo.InvariantCulture), 0),
                (s.Count(CheckStatus.Skipped).ToString(CultureInfo.InvariantCulture), 0),
                ((s.Count(CheckStatus.Unsupported) + s.Count(CheckStatus.Error)).ToString(CultureInfo.InvariantCulture), 0),
            });
        }

        sheets.Add(("Сводка", summary));

        var header = new[] { "ElementId", "UniqueId", "Имя", "Тип Renga", "Группа", "Класс IFC", "Статус", "Требование", "Свойство IFC", "Источник", "Ожидалось", "Факт", "Сообщение" };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Сводка" };
        foreach (var s in run.Specifications)
        {
            var rows = new List<List<(string, int)>> { header.Select(h => (h, 1)).ToList() };
            foreach (var o in s.Objects)
            {
                foreach (var c in o.Checks)
                {
                    var style = c.Status switch { CheckStatus.Fail => 2, CheckStatus.Pass => 0, CheckStatus.Warning => 4, _ => 0 };
                    rows.Add(new()
                    {
                        (o.Object.Id.ToString(CultureInfo.InvariantCulture), 0), (o.Object.Key, 0), (o.Object.Name, 0), (o.Object.NativeType, 0), (o.Object.GroupDisplay, 0),
                        (o.Object.IfcClass ?? string.Empty, 0), (ReportBuilder.StatusText(c.Status), style), (c.RequirementIndex < 0 ? "запрещённая спецификация" : c.Facet.Describe(), 0),
                        (c.Target ?? string.Empty, 0), (c.Source ?? string.Empty, 0), (c.Expected ?? string.Empty, 0), (c.Actual ?? string.Empty, 0), (c.Message, 0),
                    });
                }
            }

            sheets.Add((UniqueSheetName(s.Specification.DisplayName, names), rows));
        }

        WritePackage(path, sheets);
    }

    private static string UniqueSheetName(string name, HashSet<string> used)
    {
        var clean = new string(name.Select(ch => "[]:*?/\\".Contains(ch) ? ' ' : ch).ToArray()).Trim();
        if (clean.Length == 0)
        {
            clean = "Лист";
        }

        var baseName = clean.Length > 28 ? clean[..28].Trim() : clean;
        var candidate = baseName;
        for (var i = 2; !used.Add(candidate); i++)
        {
            candidate = (baseName.Length > 25 ? baseName[..25] : baseName) + " " + i.ToString(CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    private static void WritePackage(string path, List<(string Name, List<List<(string Text, int Style)>> Rows)> sheets)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Entry(zip, "[Content_Types].xml", w =>
        {
            w.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
            Default(w, "rels", "application/vnd.openxmlformats-package.relationships+xml");
            Default(w, "xml", "application/xml");
            Override(w, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
            Override(w, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
            for (var i = 1; i <= sheets.Count; i++)
            {
                Override(w, $"/xl/worksheets/sheet{i}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
            }

            w.WriteEndElement();
        });
        Entry(zip, "_rels/.rels", w =>
        {
            w.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
            Rel(w, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml");
            w.WriteEndElement();
        });
        Entry(zip, "xl/workbook.xml", w =>
        {
            const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            w.WriteStartElement("workbook", ns);
            w.WriteAttributeString("xmlns", "r", null, "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
            w.WriteStartElement("sheets", ns);
            for (var i = 0; i < sheets.Count; i++)
            {
                w.WriteStartElement("sheet", ns);
                w.WriteAttributeString("name", sheets[i].Name);
                w.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships", "rId" + (i + 1).ToString(CultureInfo.InvariantCulture));
                w.WriteEndElement();
            }

            w.WriteEndElement();
            w.WriteEndElement();
        });
        Entry(zip, "xl/_rels/workbook.xml.rels", w =>
        {
            w.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
            for (var i = 1; i <= sheets.Count; i++)
            {
                Rel(w, "rId" + i.ToString(CultureInfo.InvariantCulture), "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", $"worksheets/sheet{i}.xml");
            }

            Rel(w, "rId" + (sheets.Count + 1).ToString(CultureInfo.InvariantCulture), "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml");
            w.WriteEndElement();
        });
        EntryRaw(zip, "xl/styles.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                "<fonts count=\"2\"><font><sz val=\"10\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"10\"/><name val=\"Calibri\"/></font></fonts>" +
                "<fills count=\"5\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
                "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFDE2E1\"/></patternFill></fill>" +
                "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDCF5E3\"/></patternFill></fill>" +
                "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFFF1D6\"/></patternFill></fill></fills>" +
                "<borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs>" +
                "<cellXfs count=\"5\"><xf fontId=\"0\" fillId=\"0\"/><xf fontId=\"1\" fillId=\"0\" applyFont=\"1\"/>" +
                "<xf fontId=\"0\" fillId=\"2\" applyFill=\"1\"/><xf fontId=\"0\" fillId=\"3\" applyFill=\"1\"/><xf fontId=\"0\" fillId=\"4\" applyFill=\"1\"/></cellXfs>" +
                "</styleSheet>");

        for (var i = 0; i < sheets.Count; i++)
        {
            var rows = sheets[i].Rows;
            Entry(zip, $"xl/worksheets/sheet{i + 1}.xml", w =>
            {
                const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                w.WriteStartElement("worksheet", ns);
                w.WriteStartElement("sheetData", ns);
                for (var r = 0; r < rows.Count; r++)
                {
                    w.WriteStartElement("row", ns);
                    w.WriteAttributeString("r", (r + 1).ToString(CultureInfo.InvariantCulture));
                    for (var c = 0; c < rows[r].Count; c++)
                    {
                        var (text, style) = rows[r][c];
                        w.WriteStartElement("c", ns);
                        w.WriteAttributeString("r", Col(c) + (r + 1).ToString(CultureInfo.InvariantCulture));
                        w.WriteAttributeString("t", "inlineStr");
                        if (style != 0)
                        {
                            w.WriteAttributeString("s", style.ToString(CultureInfo.InvariantCulture));
                        }

                        w.WriteStartElement("is", ns);
                        w.WriteStartElement("t", ns);
                        w.WriteAttributeString("xml", "space", null, "preserve");
                        w.WriteString(Sanitize(text));
                        w.WriteEndElement();
                        w.WriteEndElement();
                        w.WriteEndElement();
                    }

                    w.WriteEndElement();
                }

                w.WriteEndElement();
                if (rows.Count > 1)
                {
                    w.WriteStartElement("autoFilter", ns);
                    var lastCol = rows.Max(r => r.Count);
                    w.WriteAttributeString("ref", "A1:" + Col(Math.Max(0, lastCol - 1)) + rows.Count.ToString(CultureInfo.InvariantCulture));
                    w.WriteEndElement();
                }

                w.WriteEndElement();
            });
        }
    }

    private static string Sanitize(string s) => new(s.Where(ch => ch is '\t' or '\n' or '\r' || ch >= ' ').ToArray());

    private static string Col(int index)
    {
        var s = string.Empty;
        index++;
        while (index > 0)
        {
            var m = (index - 1) % 26;
            s = (char)('A' + m) + s;
            index = (index - m - 1) / 26;
        }

        return s;
    }

    private static void Entry(ZipArchive zip, string name, Action<XmlWriter> write)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = e.Open();
        using var w = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        w.WriteStartDocument(true);
        write(w);
        w.WriteEndDocument();
    }

    private static void EntryRaw(ZipArchive zip, string name, string content)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = e.Open();
        var bytes = new UTF8Encoding(false).GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static void Default(XmlWriter w, string ext, string type)
    {
        w.WriteStartElement("Default", "http://schemas.openxmlformats.org/package/2006/content-types");
        w.WriteAttributeString("Extension", ext);
        w.WriteAttributeString("ContentType", type);
        w.WriteEndElement();
    }

    private static void Override(XmlWriter w, string part, string type)
    {
        w.WriteStartElement("Override", "http://schemas.openxmlformats.org/package/2006/content-types");
        w.WriteAttributeString("PartName", part);
        w.WriteAttributeString("ContentType", type);
        w.WriteEndElement();
    }

    private static void Rel(XmlWriter w, string id, string type, string target)
    {
        w.WriteStartElement("Relationship", "http://schemas.openxmlformats.org/package/2006/relationships");
        w.WriteAttributeString("Id", id);
        w.WriteAttributeString("Type", type);
        w.WriteAttributeString("Target", target);
        w.WriteEndElement();
    }
}
