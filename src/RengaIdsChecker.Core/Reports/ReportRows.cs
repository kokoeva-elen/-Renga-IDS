using RengaIdsChecker.Core.Engine;

namespace RengaIdsChecker.Core.Reports;

/// <summary>Плоская строка отчёта: одна проверка (объект × требование).</summary>
public sealed record ReportRow(
    int SpecIndex,
    string Specification,
    string Requirement,
    int ObjectId,
    string ObjectKey,
    string ObjectName,
    string NativeType,
    string GroupDisplay,
    string? IfcClass,
    CheckStatus Status,
    IssueKind Issue,
    string? Target,
    string? Source,
    string? Expected,
    string? Actual,
    string Message);

/// <summary>Группа строк: объекты одной группы (стиль / тип) с одинаковым замечанием по одной спецификации.</summary>
public sealed record ReportGroup(
    int SpecIndex,
    string Specification,
    CheckStatus Status,
    string GroupDisplay,
    string? IfcClass,
    IReadOnlyList<ReportRow> Rows)
{
    public IReadOnlyList<int> ObjectIds => Rows.Select(r => r.ObjectId).Distinct().ToList();

    public IReadOnlyList<string> Messages => Rows.Where(r => !string.IsNullOrEmpty(r.Message)).Select(r => r.Message).Distinct().ToList();
}

public static class ReportBuilder
{
    public static string StatusText(CheckStatus s) => s switch
    {
        CheckStatus.Pass => "OK",
        CheckStatus.Fail => "Ошибка",
        CheckStatus.Skipped => "Пропущено",
        CheckStatus.Warning => "Предупреждение",
        CheckStatus.Unsupported => "Не поддерживается",
        CheckStatus.Error => "Сбой проверки",
        _ => s.ToString(),
    };

    public static string StatusText(SpecStatus s) => s switch
    {
        SpecStatus.Pass => "Выполнено",
        SpecStatus.Fail => "Нарушено",
        SpecStatus.NotApplicable => "Нет применимых объектов",
        SpecStatus.Skipped => "Пропущено (версия IFC)",
        SpecStatus.InvalidIds => "Недопустимый IDS",
        SpecStatus.Unsupported => "Не поддерживается",
        SpecStatus.Partial => "Проверено частично",
        SpecStatus.Error => "Сбой проверки",
        _ => s.ToString(),
    };

    public static string StatusText(OverallStatus s) => s switch
    {
        OverallStatus.Pass => "Требования выполнены",
        OverallStatus.Fail => "Есть нарушения",
        OverallStatus.Incomplete => "Нарушений нет, но проверка неполная",
        OverallStatus.IdsInvalid => "IDS-файл недопустим, модель не проверялась",
        _ => s.ToString(),
    };

    public static IEnumerable<ReportRow> Rows(CheckRun run)
    {
        foreach (var spec in run.Specifications)
        {
            foreach (var o in spec.Objects)
            {
                foreach (var c in o.Checks)
                {
                    yield return new ReportRow(
                        spec.Specification.Index,
                        spec.Specification.DisplayName,
                        c.RequirementIndex < 0 ? "запрещённая спецификация" : c.Facet.Describe(),
                        o.Object.Id,
                        o.Object.Key,
                        o.Object.Name,
                        o.Object.NativeType,
                        o.Object.GroupDisplay,
                        o.Object.IfcClass,
                        c.Status,
                        c.Issue,
                        c.Target,
                        c.Source,
                        c.Expected,
                        c.Actual,
                        c.Message);
                }
            }
        }
    }

    /// <summary>
    /// Группировка как в таблице плагина: спецификация × группа объектов (стиль / тип) × итоговый статус × набор сообщений.
    /// </summary>
    public static List<ReportGroup> Groups(CheckRun run, Func<CheckStatus, bool>? filter = null)
    {
        var groups = new List<ReportGroup>();
        foreach (var spec in run.Specifications)
        {
            var perObject = spec.Objects.Select(o => (Obj: o, Status: o.Status, Signature: string.Join("\n",
                o.Checks.Where(c => c.Status != CheckStatus.Pass).Select(c => c.Status + "|" + Normalize(c.Message)).OrderBy(x => x, StringComparer.Ordinal))));
            foreach (var g in perObject.GroupBy(x => (x.Obj.Object.GroupKey, x.Status, x.Signature)))
            {
                if (filter is not null && !filter(g.Key.Status))
                {
                    continue;
                }

                var rows = new List<ReportRow>();
                foreach (var item in g)
                {
                    var checks = item.Obj.Checks.Where(c => c.Status != CheckStatus.Pass).ToList();
                    if (checks.Count == 0)
                    {
                        rows.Add(new ReportRow(spec.Specification.Index, spec.Specification.DisplayName, string.Empty, item.Obj.Object.Id, item.Obj.Object.Key,
                            item.Obj.Object.Name, item.Obj.Object.NativeType, item.Obj.Object.GroupDisplay, item.Obj.Object.IfcClass, CheckStatus.Pass, IssueKind.None,
                            null, null, null, null, string.Empty));
                        continue;
                    }

                    foreach (var c in checks)
                    {
                        rows.Add(new ReportRow(spec.Specification.Index, spec.Specification.DisplayName, c.RequirementIndex < 0 ? "запрещённая спецификация" : c.Facet.Describe(),
                            item.Obj.Object.Id, item.Obj.Object.Key, item.Obj.Object.Name, item.Obj.Object.NativeType, item.Obj.Object.GroupDisplay,
                            item.Obj.Object.IfcClass, c.Status, c.Issue, c.Target, c.Source, c.Expected, c.Actual, c.Message));
                    }
                }

                var first = g.First().Obj.Object;
                groups.Add(new ReportGroup(spec.Specification.Index, spec.Specification.DisplayName, g.Key.Status, first.GroupDisplay, first.IfcClass, rows));
            }
        }

        return groups
            .OrderBy(g => g.SpecIndex)
            .ThenBy(g => StatusOrder(g.Status))
            .ThenBy(g => g.GroupDisplay, StringComparer.CurrentCulture)
            .ToList();
    }

    public static int StatusOrder(CheckStatus s) => s switch
    {
        CheckStatus.Fail => 0,
        CheckStatus.Error => 1,
        CheckStatus.Unsupported => 2,
        CheckStatus.Warning => 3,
        CheckStatus.Skipped => 4,
        _ => 5,
    };

    /// <summary>Убирает из сообщения фактическое значение, чтобы объекты с разными неверными значениями попадали в одну группу.</summary>
    private static string Normalize(string message)
    {
        var i = message.IndexOf("факт «", StringComparison.Ordinal);
        if (i < 0)
        {
            return message;
        }

        var j = message.IndexOf('»', i);
        return j < 0 ? message : message[..i] + "факт «…" + message[j..];
    }
}
