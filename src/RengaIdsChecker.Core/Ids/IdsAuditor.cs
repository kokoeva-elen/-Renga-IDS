using System.Text.RegularExpressions;
using RengaIdsChecker.Core.Matching;

namespace RengaIdsChecker.Core.Ids;

/// <summary>
/// Семантический аудит IDS сверх XSD (правила IDS 1.0 из документации buildingSMART и тестов «invalid-»).
/// Спецификация с ошибкой аудита не проверяется и получает статус InvalidIds (не Pass).
/// </summary>
public static partial class IdsAuditor
{
    private static readonly HashSet<string> IntegerTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "IFCINTEGER", "IFCPOSITIVEINTEGER", "IFCCOUNTMEASURE", "IFCDAYINMONTHNUMBER", "IFCMONTHINYEARNUMBER",
        "IFCDIMENSIONCOUNT", "IFCCARDINALPOINTREFERENCE",
    };

    private static readonly HashSet<string> BooleanTypes = new(StringComparer.OrdinalIgnoreCase) { "IFCBOOLEAN", "IFCLOGICAL" };

    private static readonly HashSet<string> StringTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "IFCLABEL", "IFCTEXT", "IFCIDENTIFIER", "IFCDESCRIPTIVEMEASURE", "IFCURIREFERENCE", "IFCDATE", "IFCDATETIME",
        "IFCTIME", "IFCDURATION", "IFCTIMESTAMP", "IFCGLOBALLYUNIQUEID",
    };

    public static void Audit(IdsDocument doc, IdsLoadResult result)
    {
        foreach (var spec in doc.Specifications)
        {
            var errors = new List<string>();

            if (spec.IfcVersions.Count == 0)
            {
                errors.Add("не указан ifcVersion");
            }

            if (spec.Cardinality == SpecificationCardinality.Prohibited && spec.Requirements.Count > 0)
            {
                errors.Add("запрещённая спецификация (maxOccurs = 0) не может содержать требований");
            }

            foreach (var f in spec.Applicability)
            {
                AuditFacet(f, isRequirement: false, errors, result, spec.Index);
            }

            foreach (var f in spec.Requirements)
            {
                AuditFacet(f, isRequirement: true, errors, result, spec.Index);
            }

            if (errors.Count > 0)
            {
                result.InvalidSpecifications.Add(spec.Index);
                foreach (var e in errors.Distinct())
                {
                    result.Diagnostics.Add(new IdsDiagnostic(DiagnosticSeverity.Error, DiagnosticKind.Audit,
                        $"Спецификация «{spec.DisplayName}»: {e}.", spec.Line, SpecificationIndex: spec.Index));
                }
            }
        }
    }

    private static void AuditFacet(Facet f, bool isRequirement, List<string> errors, IdsLoadResult result, int specIndex)
    {
        switch (f)
        {
            case EntityFacet e:
                AuditEntity(e, errors);
                break;
            case PartOfFacet p:
                AuditEntity(p.Entity, errors);
                if (isRequirement && p.Cardinality == FacetCardinality.Optional)
                {
                    errors.Add("фасет partOf не допускает кардинальность optional");
                }

                break;
            case PropertyFacet p:
                if (p.Value is not null && p.DataType is null)
                {
                    errors.Add($"для свойства {p.BaseName} задано значение без dataType");
                }

                if (isRequirement && p.Cardinality == FacetCardinality.Prohibited && (p.Value is not null || p.DataType is not null))
                {
                    errors.Add($"запрещённое свойство {p.BaseName} не может иметь dataType или значения");
                }

                if (isRequirement && p.Cardinality == FacetCardinality.Optional && p.Value is null && p.DataType is null)
                {
                    errors.Add($"необязательное свойство {p.BaseName} без dataType и значения не имеет смысла");
                }

                if (p.DataType is not null && !DataTypeName().IsMatch(p.DataType))
                {
                    errors.Add($"dataType «{p.DataType}» должен быть именем типа IFC в верхнем регистре");
                }

                if (p.Value is not null && p.DataType is not null)
                {
                    AuditLiteralAgainstType(p.Value, p.DataType, errors);
                }

                break;
            case ClassificationFacet c:
                if (isRequirement && c.Cardinality == FacetCardinality.Optional && c.Value is null)
                {
                    errors.Add("необязательная классификация без значения не имеет смысла");
                }

                break;
            case MaterialFacet m:
                if (isRequirement && m.Cardinality == FacetCardinality.Optional && m.Value is null)
                {
                    errors.Add("необязательный материал без значения не имеет смысла");
                }

                break;
        }

        foreach (var v in ValuesOf(f))
        {
            AuditPatterns(v, errors, result, specIndex, f.Line);
        }
    }

    private static void AuditEntity(EntityFacet e, List<string> errors)
    {
        foreach (var name in Literals(e.Name))
        {
            if (!EntityName().IsMatch(name))
            {
                errors.Add($"класс IFC «{name}» должен быть записан прописными буквами (например, IFCWALL)");
            }
        }

        if (e.PredefinedType is not null)
        {
            foreach (var pt in Literals(e.PredefinedType))
            {
                if (pt.Length == 0)
                {
                    errors.Add("пустой predefinedType");
                }
            }
        }
    }

    private static void AuditLiteralAgainstType(IdsValue v, string dataType, List<string> errors)
    {
        var restriction = v.Restriction;
        if (restriction is not null && restriction.Patterns.Count > 0 && !StringTypes.Contains(dataType))
        {
            errors.Add($"шаблон применим только к строковым типам, а dataType = {dataType}");
        }

        foreach (var lit in Literals(v))
        {
            if (BooleanTypes.Contains(dataType))
            {
                if (lit is not ("true" or "false"))
                {
                    errors.Add($"логическое значение «{lit}» должно быть записано как true или false (строчными)");
                }
            }
            else if (IntegerTypes.Contains(dataType))
            {
                if (!IntegerLiteral().IsMatch(lit))
                {
                    errors.Add($"значение «{lit}» не является целым числом для {dataType}");
                }
            }
            else if (!StringTypes.Contains(dataType) && dataType.EndsWith("MEASURE", StringComparison.OrdinalIgnoreCase) || dataType.Equals("IFCREAL", StringComparison.OrdinalIgnoreCase))
            {
                if (!DoubleLiteral().IsMatch(lit))
                {
                    errors.Add($"значение «{lit}» не является числом в формате xs:double для {dataType}");
                }
            }
        }

        if (restriction is not null)
        {
            foreach (var bound in new[] { restriction.MinInclusive, restriction.MaxInclusive, restriction.MinExclusive, restriction.MaxExclusive })
            {
                if (bound is not null && !DoubleLiteral().IsMatch(bound))
                {
                    errors.Add($"граница «{bound}» не является числом");
                }
            }
        }
    }

    private static void AuditPatterns(IdsValue v, List<string> errors, IdsLoadResult result, int specIndex, int line)
    {
        if (v.Restriction is null)
        {
            return;
        }

        foreach (var p in v.Restriction.Patterns)
        {
            var t = XsdPattern.Translate(p);
            if (t.Regex is null)
            {
                errors.Add($"шаблон «{p}» недопустим: {t.Error}");
            }
            else if (t.CompatibilityNote is not null)
            {
                result.Diagnostics.Add(new IdsDiagnostic(DiagnosticSeverity.Warning, DiagnosticKind.Compatibility,
                    $"Шаблон «{p}»: {t.CompatibilityNote}. Другие проверяющие программы могут обработать его иначе.", line, SpecificationIndex: specIndex));
            }
        }
    }

    private static IEnumerable<string> Literals(IdsValue? v)
    {
        if (v is null)
        {
            yield break;
        }

        if (v.SimpleValue is not null)
        {
            yield return v.SimpleValue;
        }
        else if (v.Restriction is not null)
        {
            foreach (var e in v.Restriction.Enumeration)
            {
                yield return e;
            }
        }
    }

    private static IEnumerable<IdsValue> ValuesOf(Facet f) => f switch
    {
        EntityFacet e => new[] { e.Name, e.PredefinedType }.OfType<IdsValue>(),
        AttributeFacet a => new[] { a.Name, a.Value }.OfType<IdsValue>(),
        PropertyFacet p => new[] { p.PropertySet, p.BaseName, p.Value }.OfType<IdsValue>(),
        ClassificationFacet c => new[] { c.System, c.Value }.OfType<IdsValue>(),
        MaterialFacet m => new[] { m.Value }.OfType<IdsValue>(),
        PartOfFacet p => new[] { p.Entity.Name, p.Entity.PredefinedType }.OfType<IdsValue>(),
        _ => Enumerable.Empty<IdsValue>(),
    };

    [GeneratedRegex(@"^IFC[A-Z0-9_]+$")]
    private static partial Regex EntityName();

    [GeneratedRegex(@"^IFC[A-Z0-9_]+$")]
    private static partial Regex DataTypeName();

    [GeneratedRegex(@"^[+-]?\d+$")]
    private static partial Regex IntegerLiteral();

    [GeneratedRegex(@"^([+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?|INF|-INF|NaN)$")]
    private static partial Regex DoubleLiteral();
}
