using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace RengaIdsChecker.Core.Ids;

/// <summary>
/// Схема IDS 1.0 для офлайн-проверки. Исходный файл buildingSMART встроен без изменений (лицензия CC BY-ND 4.0);
/// внешние импорты и ссылки на схему XML Schema заменяются в памяти.
/// </summary>
internal static class IdsSchemaProvider
{
    private static readonly Lazy<XmlSchemaSet> Schemas = new(Build);

    public static XmlSchemaSet Get() => Schemas.Value;

    private static XmlSchemaSet Build()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("RengaIdsChecker.Core.ids-1.0.xsd")
            ?? throw new InvalidOperationException("Встроенная схема IDS не найдена.");
        using var reader = new StreamReader(stream);
        var xsd = reader.ReadToEnd();

        xsd = Regex.Replace(xsd, @"\s*<xs:import namespace=""http://www\.w3\.org/[^""]*""[^>]*/>", string.Empty);
        xsd = xsd.Replace(
            "<xs:element ref=\"xs:restriction\" minOccurs=\"1\" maxOccurs=\"1\"/>",
            "<xs:any namespace=\"http://www.w3.org/2001/XMLSchema\" processContents=\"skip\" minOccurs=\"1\" maxOccurs=\"1\"/>",
            StringComparison.Ordinal);
        xsd = xsd.Replace(
            "<xs:attributeGroup ref=\"xs:occurs\"/>",
            "<xs:attribute name=\"minOccurs\" type=\"xs:nonNegativeInteger\" use=\"optional\" default=\"1\"/>" +
            "<xs:attribute name=\"maxOccurs\" type=\"ids:rengaAllNNI\" use=\"optional\" default=\"1\"/>",
            StringComparison.Ordinal);
        xsd = xsd.Replace(
            "</xs:schema>",
            "<xs:simpleType name=\"rengaAllNNI\"><xs:union memberTypes=\"xs:nonNegativeInteger\"><xs:simpleType>" +
            "<xs:restriction base=\"xs:NMTOKEN\"><xs:enumeration value=\"unbounded\"/></xs:restriction>" +
            "</xs:simpleType></xs:union></xs:simpleType></xs:schema>",
            StringComparison.Ordinal);

        var set = new XmlSchemaSet { XmlResolver = null };
        using var xr = XmlReader.Create(new StringReader(xsd), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        set.Add(IdsReader.Namespace, xr);
        set.Compile();
        return set;
    }
}

/// <summary>Чтение IDS 1.0: XML → XSD → модель → семантический аудит.</summary>
public static class IdsReader
{
    public const string Namespace = "http://standards.buildingsmart.org/IDS";
    public const string XsNamespace = "http://www.w3.org/2001/XMLSchema";

    private static readonly XNamespace Ids = Namespace;
    private static readonly XNamespace Xs = XsNamespace;

    public static IdsLoadResult Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return Load(bytes, path);
    }

    public static IdsLoadResult Load(byte[] bytes, string? sourcePath = null)
    {
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var diagnostics = new List<IdsDiagnostic>();

        // 1. XML + XSD.
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            ValidationType = ValidationType.Schema,
            ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings,
        };
        settings.Schemas.Add(IdsSchemaProvider.Get());
        settings.ValidationEventHandler += (_, e) => diagnostics.Add(new IdsDiagnostic(
            e.Severity == XmlSeverityType.Error ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning,
            DiagnosticKind.Xsd,
            e.Message,
            e.Exception?.LineNumber,
            e.Exception?.LinePosition));

        XDocument xdoc;
        try
        {
            using var ms = new MemoryStream(bytes);
            using var reader = XmlReader.Create(ms, settings);
            xdoc = XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            var failed = new IdsLoadResult();
            failed.Diagnostics.Add(new IdsDiagnostic(DiagnosticSeverity.Error, DiagnosticKind.Xml, ex.Message, ex.LineNumber, ex.LinePosition));
            return failed;
        }

        var root = xdoc.Root;
        if (root is null || root.Name != Ids + "ids")
        {
            var failed = new IdsLoadResult();
            failed.Diagnostics.AddRange(diagnostics);
            failed.Diagnostics.Add(new IdsDiagnostic(DiagnosticSeverity.Error, DiagnosticKind.Xsd,
                $"Корневой элемент должен быть ids в пространстве имён {Namespace}."));
            return failed;
        }

        // 2. Модель (строится и при ошибках XSD — для показа содержимого; проверка модели при этом не запускается).
        IdsDocument? document = null;
        try
        {
            document = BuildDocument(root, sourcePath, sha, diagnostics);
        }
        catch (FormatException ex)
        {
            diagnostics.Add(new IdsDiagnostic(DiagnosticSeverity.Error, DiagnosticKind.Xsd, ex.Message));
        }

        var result = new IdsLoadResult { Document = document };
        result.Diagnostics.AddRange(diagnostics);

        // 3. Семантический аудит.
        if (document is not null)
        {
            IdsAuditor.Audit(document, result);
        }

        return result;
    }

    private static IdsDocument BuildDocument(XElement root, string? sourcePath, string sha, List<IdsDiagnostic> diagnostics)
    {
        var info = root.Element(Ids + "info");
        var doc = new IdsDocument
        {
            Title = info?.Element(Ids + "title")?.Value ?? "(без названия)",
            Version = info?.Element(Ids + "version")?.Value,
            Author = info?.Element(Ids + "author")?.Value,
            Date = info?.Element(Ids + "date")?.Value,
            Description = info?.Element(Ids + "description")?.Value,
            Purpose = info?.Element(Ids + "purpose")?.Value,
            SourcePath = sourcePath,
            Sha256 = sha,
        };

        var index = 0;
        foreach (var specEl in root.Element(Ids + "specifications")?.Elements(Ids + "specification") ?? Enumerable.Empty<XElement>())
        {
            var applicabilityEl = specEl.Element(Ids + "applicability");
            var (min, max) = ReadOccurs(applicabilityEl, diagnostics, index);
            var spec = new Specification
            {
                Name = (string?)specEl.Attribute("name") ?? $"Спецификация {index + 1}",
                Index = index,
                Identifier = (string?)specEl.Attribute("identifier"),
                Description = (string?)specEl.Attribute("description"),
                Instructions = (string?)specEl.Attribute("instructions"),
                IfcVersions = ((string?)specEl.Attribute("ifcVersion") ?? string.Empty)
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                MinOccurs = min,
                MaxOccurs = max,
                Line = LineOf(specEl),
            };

            if (applicabilityEl is not null)
            {
                foreach (var f in applicabilityEl.Elements())
                {
                    var facet = ReadFacet(f, isRequirement: false, diagnostics, index);
                    if (facet is not null)
                    {
                        spec.Applicability.Add(facet);
                    }
                }
            }

            var requirementsEl = specEl.Element(Ids + "requirements");
            if (requirementsEl is not null)
            {
                foreach (var f in requirementsEl.Elements())
                {
                    var facet = ReadFacet(f, isRequirement: true, diagnostics, index);
                    if (facet is not null)
                    {
                        spec.Requirements.Add(facet);
                    }
                }
            }

            doc.Specifications.Add(spec);
            index++;
        }

        return doc;
    }

    private static (int Min, int? Max) ReadOccurs(XElement? applicability, List<IdsDiagnostic> diagnostics, int specIndex)
    {
        var minText = (string?)applicability?.Attribute("minOccurs");
        var maxText = (string?)applicability?.Attribute("maxOccurs");
        var min = 1;
        if (minText is not null && !int.TryParse(minText, NumberStyles.None, CultureInfo.InvariantCulture, out min))
        {
            min = 1;
        }

        int? max = 1;
        if (maxText is not null)
        {
            if (maxText == "unbounded")
            {
                max = null;
            }
            else if (int.TryParse(maxText, NumberStyles.None, CultureInfo.InvariantCulture, out var m))
            {
                max = m;
            }
        }

        // IDS 1.0 допускает три сочетания: (1, unbounded), (0, unbounded), (0, 0).
        if (!(max is null && min is 0 or 1) && !(min == 0 && max == 0))
        {
            diagnostics.Add(new IdsDiagnostic(DiagnosticSeverity.Warning, DiagnosticKind.Audit,
                $"Нестандартная кардинальность применимости minOccurs={minText ?? "1"}, maxOccurs={maxText ?? "1"}; " +
                "IDS 1.0 допускает (1, unbounded), (0, unbounded) и (0, 0). Конечное maxOccurs > 0 трактуется как unbounded.",
                LineOf(applicability), SpecificationIndex: specIndex));
            if (max is > 0)
            {
                max = null;
            }
        }

        return (min, max);
    }

    private static Facet? ReadFacet(XElement el, bool isRequirement, List<IdsDiagnostic> diagnostics, int specIndex)
    {
        var cardinality = ReadCardinality((string?)el.Attribute("cardinality"));
        var instructions = (string?)el.Attribute("instructions");
        var line = LineOf(el);
        switch (el.Name.LocalName)
        {
            case "entity":
                return ReadEntity(el, diagnostics, specIndex);
            case "attribute":
                return new AttributeFacet
                {
                    Name = ReadValue(el.Element(Ids + "name"), diagnostics, specIndex) ?? IdsValue.Simple(string.Empty),
                    Value = ReadValue(el.Element(Ids + "value"), diagnostics, specIndex),
                    Cardinality = cardinality,
                    Instructions = instructions,
                    Line = line,
                };
            case "property":
                return new PropertyFacet
                {
                    PropertySet = ReadValue(el.Element(Ids + "propertySet"), diagnostics, specIndex) ?? IdsValue.Simple(string.Empty),
                    BaseName = ReadValue(el.Element(Ids + "baseName"), diagnostics, specIndex) ?? IdsValue.Simple(string.Empty),
                    Value = ReadValue(el.Element(Ids + "value"), diagnostics, specIndex),
                    DataType = (string?)el.Attribute("dataType"),
                    Uri = (string?)el.Attribute("uri"),
                    Cardinality = cardinality,
                    Instructions = instructions,
                    Line = line,
                };
            case "classification":
                return new ClassificationFacet
                {
                    System = ReadValue(el.Element(Ids + "system"), diagnostics, specIndex),
                    Value = ReadValue(el.Element(Ids + "value"), diagnostics, specIndex),
                    Uri = (string?)el.Attribute("uri"),
                    Cardinality = cardinality,
                    Instructions = instructions,
                    Line = line,
                };
            case "material":
                return new MaterialFacet
                {
                    Value = ReadValue(el.Element(Ids + "value"), diagnostics, specIndex),
                    Uri = (string?)el.Attribute("uri"),
                    Cardinality = cardinality,
                    Instructions = instructions,
                    Line = line,
                };
            case "partOf":
                var entityEl = el.Element(Ids + "entity");
                if (entityEl is null)
                {
                    return null;
                }

                return new PartOfFacet
                {
                    Entity = ReadEntity(entityEl, diagnostics, specIndex),
                    Relation = (string?)el.Attribute("relation"),
                    Cardinality = cardinality,
                    Instructions = instructions,
                    Line = line,
                };
            default:
                return null;
        }
    }

    private static EntityFacet ReadEntity(XElement el, List<IdsDiagnostic> diagnostics, int specIndex) => new()
    {
        Name = ReadValue(el.Element(Ids + "name"), diagnostics, specIndex) ?? IdsValue.Simple(string.Empty),
        PredefinedType = ReadValue(el.Element(Ids + "predefinedType"), diagnostics, specIndex),
        Instructions = (string?)el.Attribute("instructions"),
        Line = LineOf(el),
    };

    private static FacetCardinality ReadCardinality(string? text) => text switch
    {
        "optional" => FacetCardinality.Optional,
        "prohibited" => FacetCardinality.Prohibited,
        _ => FacetCardinality.Required,
    };

    private static IdsValue? ReadValue(XElement? el, List<IdsDiagnostic> diagnostics, int specIndex)
    {
        if (el is null)
        {
            return null;
        }

        var simple = el.Element(Ids + "simpleValue");
        if (simple is not null)
        {
            return IdsValue.Simple(simple.Value);
        }

        var r = el.Element(Xs + "restriction");
        if (r is null)
        {
            return null;
        }

        var restriction = new IdsRestriction { Base = (string?)r.Attribute("base") };
        foreach (var c in r.Elements())
        {
            var value = (string?)c.Attribute("value");
            if (c.Name.Namespace != Xs || value is null)
            {
                diagnostics.Add(new IdsDiagnostic(DiagnosticSeverity.Error, DiagnosticKind.Xsd,
                    $"Недопустимый элемент «{c.Name.LocalName}» в xs:restriction или нет атрибута value.", LineOf(c), SpecificationIndex: specIndex));
                continue;
            }

            switch (c.Name.LocalName)
            {
                case "enumeration": restriction.Enumeration.Add(value); break;
                case "pattern": restriction.Patterns.Add(value); break;
                case "minInclusive": restriction.MinInclusive = value; break;
                case "maxInclusive": restriction.MaxInclusive = value; break;
                case "minExclusive": restriction.MinExclusive = value; break;
                case "maxExclusive": restriction.MaxExclusive = value; break;
                case "length": restriction.Length = ParseLength(value, c, diagnostics, specIndex); break;
                case "minLength": restriction.MinLength = ParseLength(value, c, diagnostics, specIndex); break;
                case "maxLength": restriction.MaxLength = ParseLength(value, c, diagnostics, specIndex); break;
                default:
                    diagnostics.Add(new IdsDiagnostic(DiagnosticSeverity.Error, DiagnosticKind.Audit,
                        $"Ограничение xs:{c.Name.LocalName} не входит в IDS 1.0 (допустимы enumeration, pattern, границы, длина).",
                        LineOf(c), SpecificationIndex: specIndex));
                    break;
            }
        }

        return new IdsValue { Restriction = restriction };
    }

    private static int? ParseLength(string value, XElement el, List<IdsDiagnostic> diagnostics, int specIndex)
    {
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
        {
            return n;
        }

        diagnostics.Add(new IdsDiagnostic(DiagnosticSeverity.Error, DiagnosticKind.Xsd,
            $"Длина «{value}» должна быть неотрицательным целым.", LineOf(el), SpecificationIndex: specIndex));
        return null;
    }

    private static int LineOf(XObject? o) => o is IXmlLineInfo li && li.HasLineInfo() ? li.LineNumber : 0;
}
