using System.Diagnostics;
using RengaIdsChecker.Core.Ids;
using RengaIdsChecker.Core.Matching;
using RengaIdsChecker.Core.Model;

namespace RengaIdsChecker.Core.Engine;

public sealed class EngineOptions
{
    /// <summary>Сравнивать строки без учёта регистра (НЕ по стандарту IDS; только для совместимости с другими инструментами).</summary>
    public bool IgnoreCase { get; init; }

    /// <summary>Считать предсказанное несовпадение типа данных нарушением (по умолчанию — предупреждение).</summary>
    public bool PredictedDataTypeIsFailure { get; init; }

    /// <summary>
    /// Пропускать спецификации, у которых ifcVersion не включает схему модели. По умолчанию — нет: официальные тесты buildingSMART
    /// проверяют спецификации независимо от ifcVersion; несовпадение выводится примечанием.
    /// </summary>
    public bool FilterByIfcVersion { get; init; }
}

/// <summary>
/// Детерминированный движок проверки по IDS 1.0 для фасетов entity, attribute и property.
/// Фасеты classification, material и partOf в этой версии возвращают «не поддерживается» (не «выполнено»).
/// </summary>
public sealed class IdsEngine
{
    private readonly EngineOptions options;

    public IdsEngine(EngineOptions? options = null) => this.options = options ?? new EngineOptions();

    public CheckRun Run(IdsLoadResult ids, CheckModel model, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var run = new CheckRun { Ids = ids, Model = model, StartedAt = DateTimeOffset.Now };
        if (!ids.CanRun || ids.Document is null)
        {
            run.Duration = sw.Elapsed;
            return run;
        }

        var specs = ids.Document.Specifications;
        for (var i = 0; i < specs.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            run.Specifications.Add(RunSpecification(specs[i], ids, model, cancellationToken));
            progress?.Report((i + 1) / (double)specs.Count);
        }

        run.Duration = sw.Elapsed;
        return run;
    }

    private SpecResult RunSpecification(Specification spec, IdsLoadResult ids, CheckModel model, CancellationToken ct)
    {
        var result = new SpecResult { Specification = spec };

        if (ids.InvalidSpecifications.Contains(spec.Index))
        {
            result.Status = SpecStatus.InvalidIds;
            result.Notes.Add("Спецификация недопустима по правилам IDS 1.0 (см. ошибки IDS) и не проверялась.");
            return result;
        }

        if (!spec.IfcVersions.Any(v => string.Equals(v, model.SchemaVersion, StringComparison.OrdinalIgnoreCase)))
        {
            if (options.FilterByIfcVersion)
            {
                result.Status = SpecStatus.Skipped;
                result.Notes.Add($"Спецификация для {string.Join(", ", spec.IfcVersions)}, модель: {model.SchemaVersion}.");
                return result;
            }

            result.Notes.Add($"Спецификация объявлена для {string.Join(", ", spec.IfcVersions)}, модель: {model.SchemaVersion}; проверена без учёта версии.");
        }

        var unsupportedApplicability = spec.Applicability.Where(f => f.Kind is not (FacetKind.Entity or FacetKind.Property or FacetKind.Attribute)).ToList();
        if (unsupportedApplicability.Count > 0)
        {
            result.Status = SpecStatus.Unsupported;
            result.Notes.Add("Применимость задана фасетами, которые эта проверка не поддерживает: " +
                string.Join(", ", unsupportedApplicability.Select(f => f.Kind)) + ". Набор применимых объектов не определён.");
            return result;
        }

        var entityFacet = spec.Applicability.OfType<EntityFacet>().FirstOrDefault();
        var predictedTypeNotes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var obj in model.Objects)
        {
            ct.ThrowIfCancellationRequested();
            if (entityFacet is not null && MatchesEntity(entityFacet, obj, nameOnly: true))
            {
                result.ObjectsOfClass++;
            }

            var applicable = IsApplicable(spec, obj, model, predictedTypeNotes);
            if (applicable is null)
            {
                result.UnknownApplicability++;
                continue;
            }

            if (applicable == false)
            {
                continue;
            }

            var or = new ObjectResult { Object = obj };
            if (spec.Cardinality == SpecificationCardinality.Prohibited)
            {
                or.Checks.Add(new FacetCheck
                {
                    RequirementIndex = -1,
                    Facet = (Facet?)entityFacet ?? spec.Applicability.First(),
                    Status = CheckStatus.Fail,
                    Issue = IssueKind.ProhibitedObject,
                    Message = "объект подпадает под запрещённую спецификацию (maxOccurs = 0)",
                });
            }
            else
            {
                for (var r = 0; r < spec.Requirements.Count; r++)
                {
                    or.Checks.Add(EvaluateRequirement(spec.Requirements[r], r, obj, model));
                }
            }

            result.Objects.Add(or);
        }

        foreach (var note in predictedTypeNotes)
        {
            result.Notes.Add(note);
        }

        if (result.UnknownApplicability > 0)
        {
            result.Notes.Add($"Для {result.UnknownApplicability} объектов применимость не определена (атрибут не сопоставлен).");
        }

        result.Status = Aggregate(spec, result);

        if (result.ApplicableCount == 0 && result.ObjectsOfClass > 0 && spec.Applicability.Count > 1)
        {
            result.Notes.Add($"В модели {result.ObjectsOfClass} объект(ов) класса {entityFacet?.Name}, но ни один не попал в выборку: " +
                "не выполнены условия применимости (" + string.Join("; ", spec.Applicability.Where(f => f is not EntityFacet).Select(f => f.Describe())) + ").");
        }

        return result;
    }

    private static SpecStatus Aggregate(Specification spec, SpecResult r)
    {
        var anyFail = r.Objects.Any(o => o.Status == CheckStatus.Fail);
        if (spec.Cardinality == SpecificationCardinality.Prohibited)
        {
            return anyFail ? SpecStatus.Fail : r.UnknownApplicability > 0 ? SpecStatus.Partial : SpecStatus.Pass;
        }

        if (anyFail)
        {
            return SpecStatus.Fail;
        }

        if (r.ApplicableCount == 0)
        {
            if (r.UnknownApplicability > 0)
            {
                return SpecStatus.Unsupported;
            }

            return spec.Cardinality == SpecificationCardinality.Required ? SpecStatus.Fail : SpecStatus.NotApplicable;
        }

        var incomplete = r.Objects.Count(o => o.Status is CheckStatus.Error or CheckStatus.Unsupported);
        if (incomplete > 0 || r.UnknownApplicability > 0)
        {
            var anyError = r.Objects.Any(o => o.Status == CheckStatus.Error);
            return incomplete < r.ApplicableCount ? SpecStatus.Partial : anyError ? SpecStatus.Error : SpecStatus.Unsupported;
        }

        return SpecStatus.Pass;
    }

    // ---------- Применимость ----------

    /// <summary>true / false / null (не определить).</summary>
    private bool? IsApplicable(Specification spec, CheckObject obj, CheckModel model, HashSet<string> predictedTypeNotes)
    {
        bool? acc = true;
        foreach (var f in spec.Applicability)
        {
            bool? m = f switch
            {
                EntityFacet e => MatchesEntity(e, obj, nameOnly: false),
                PropertyFacet p => ApplicabilityProperty(p, obj, model, predictedTypeNotes),
                AttributeFacet a => ApplicabilityAttribute(a, obj, model),
                _ => null,
            };

            if (m == false)
            {
                return false;
            }

            if (m is null)
            {
                acc = null;
            }
        }

        return acc;
    }

    private bool MatchesEntity(EntityFacet e, CheckObject obj, bool nameOnly)
    {
        if (obj.IfcClass is null || !ValueMatcher.MatchesName(e.Name, obj.IfcClass.ToUpperInvariant()))
        {
            return false;
        }

        if (nameOnly || e.PredefinedType is null)
        {
            return true;
        }

        return MatchesPredefined(e.PredefinedType, obj);
    }

    private static bool MatchesPredefined(IdsValue expected, CheckObject obj) =>
        (obj.PredefinedType is not null && ValueMatcher.MatchesName(expected, obj.PredefinedType))
        || (obj.PredefinedTypeRaw is not null && ValueMatcher.MatchesName(expected, obj.PredefinedTypeRaw));

    private bool? ApplicabilityProperty(PropertyFacet p, CheckObject obj, CheckModel model, HashSet<string> notes)
    {
        var check = EvaluateProperty(p, -1, obj, model, forApplicability: true);
        if (check.Status == CheckStatus.Warning && check.Issue == IssueKind.PredictedDataType)
        {
            notes.Add($"Применимость: {check.Message}. При проверке IFC объекты с таким типом не попадут в выборку.");
        }

        return check.Status switch
        {
            CheckStatus.Pass or CheckStatus.Warning => true,
            CheckStatus.Fail or CheckStatus.Skipped => false,
            _ => null,
        };
    }

    private bool? ApplicabilityAttribute(AttributeFacet a, CheckObject obj, CheckModel model)
    {
        var check = EvaluateAttribute(a, -1, obj, model);
        return check.Status switch
        {
            CheckStatus.Pass or CheckStatus.Warning => true,
            CheckStatus.Fail or CheckStatus.Skipped => false,
            _ => null,
        };
    }

    // ---------- Требования ----------

    private FacetCheck EvaluateRequirement(Facet f, int index, CheckObject obj, CheckModel model)
    {
        try
        {
            return f switch
            {
                PropertyFacet p => EvaluateProperty(p, index, obj, model, forApplicability: false),
                AttributeFacet a => EvaluateAttribute(a, index, obj, model),
                EntityFacet e => EvaluateEntity(e, index, obj),
                _ => new FacetCheck
                {
                    RequirementIndex = index,
                    Facet = f,
                    Status = CheckStatus.Unsupported,
                    Issue = IssueKind.UnsupportedFacet,
                    Message = $"требование «{f.Describe()}» ({f.Kind}) в предпроверке не проверяется, это покажет проверка готового IFC",
                },
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new FacetCheck
            {
                RequirementIndex = index,
                Facet = f,
                Status = CheckStatus.Error,
                Issue = IssueKind.Error,
                Message = "ошибка проверки: " + ex.Message,
            };
        }
    }

    private static FacetCheck EvaluateEntity(EntityFacet e, int index, CheckObject obj)
    {
        var ok = obj.IfcClass is not null && ValueMatcher.MatchesName(e.Name, obj.IfcClass.ToUpperInvariant())
            && (e.PredefinedType is null || MatchesPredefined(e.PredefinedType, obj));
        return new FacetCheck
        {
            RequirementIndex = index,
            Facet = e,
            Status = ok ? CheckStatus.Pass : CheckStatus.Fail,
            Issue = ok ? IssueKind.None : IssueKind.WrongEntity,
            Target = "класс IFC",
            Expected = e.Describe(),
            Actual = (obj.IfcClass ?? "не определён") + (obj.PredefinedType is null ? string.Empty : "." + obj.PredefinedType),
            Message = ok ? string.Empty : $"класс IFC {obj.IfcClass ?? "не определён"}{(obj.PredefinedType is null ? string.Empty : "." + obj.PredefinedType)}, требуется {e.Describe()}",
        };
    }

    private FacetCheck EvaluateProperty(PropertyFacet p, int index, CheckObject obj, CheckModel model, bool forApplicability)
    {
        var check = new FacetCheck { RequirementIndex = index, Facet = p, Expected = p.Value?.ToString() ?? "обязательно заполнено, любое значение" };
        var cardinality = forApplicability ? FacetCardinality.Required : p.Cardinality;
        var target = (p.PropertySet.SimpleValue ?? p.PropertySet.ToString()) + "." + (p.BaseName.SimpleValue ?? p.BaseName.ToString());
        check.Target = target;
        var condition = check.Expected;

        var psets = obj.PropertySets.Where(ps => ValueMatcher.MatchesName(p.PropertySet, ps.Name, options.IgnoreCase)).ToList();
        var perSet = psets.Select(ps => (Set: ps, Props: ps.Properties.Where(pr => ValueMatcher.MatchesName(p.BaseName, pr.Name, options.IgnoreCase)).ToList())).ToList();
        var props = perSet.SelectMany(x => x.Props).ToList();

        // Свойство отсутствует (нет набора / нет строки сопоставления).
        if (props.Count == 0)
        {
            var kind = model.IsPrediction ? IssueKind.NoMapping : psets.Count == 0 ? IssueKind.NoPropertySet : IssueKind.NoSource;
            return Absent(check, cardinality, kind, model.IsPrediction
                ? $"нет маппинга для {target}. Требование IDS: {condition}"
                : $"нет свойства {target}. Требование IDS: {condition}");
        }

        check.Source = string.Join(", ", props.Select(x => x.Source).Where(s => !string.IsNullOrEmpty(s)).Distinct());
        var src = string.IsNullOrEmpty(check.Source) ? target : $"{check.Source} (IFC: {target})";

        if (cardinality == FacetCardinality.Prohibited)
        {
            var present = props.Where(x => x.State is DataState.Value or DataState.Empty).ToList();
            if (present.Count == 0)
            {
                check.Status = CheckStatus.Pass;
                return check;
            }

            check.Status = CheckStatus.Fail;
            check.Issue = IssueKind.ProhibitedPresent;
            check.Actual = string.Join("; ", present.SelectMany(x => x.Values).Select(v => v.ToString()));
            check.Message = $"запрещённое свойство задано: {src}";
            return check;
        }

        // Каждый подходящий набор должен содержать подходящее свойство (IDS: «all matching property sets must satisfy»).
        var setWithout = perSet.FirstOrDefault(x => x.Props.Count == 0);
        if (setWithout.Set is not null && cardinality == FacetCardinality.Required)
        {
            check.Status = CheckStatus.Fail;
            check.Issue = IssueKind.NoSource;
            check.Message = $"в наборе {setWithout.Set.Name} нет свойства {p.BaseName}. Требование IDS: {condition}";
            return check;
        }

        // Источника нет / не читается / пусто.
        var notReadable = props.Where(x => x.State == DataState.NotReadable).ToList();
        if (notReadable.Count > 0 && !props.Any(x => x.HasValue))
        {
            check.Status = CheckStatus.Unsupported;
            check.Issue = IssueKind.NotReadable;
            check.Message = $"значение {src} не прочитано: {notReadable[0].Note ?? "источник не поддерживается"}";
            return check;
        }

        var missing = props.FirstOrDefault(x => !x.HasValue);
        if (missing is not null)
        {
            var kind = missing.State == DataState.NoSource ? IssueKind.NoSource : IssueKind.Empty;
            var text = kind == IssueKind.NoSource
                ? $"{DescribeMissingSource(missing, target)}. Требование IDS: {condition}"
                : $"пустое значение {DescribeSourceShort(missing, target)}. Требование IDS: {condition}";
            return Absent(check, cardinality, kind, text);
        }

        // Тип данных.
        var status = CheckStatus.Pass;
        var candidates = new Dictionary<PropertyData, List<IfcValue>>();
        foreach (var prop in props)
        {
            var values = prop.Values;
            if (p.DataType is not null && prop.ValueTypes is not null && prop.ValueTypes.Count == prop.Values.Count)
            {
                // Табличное свойство: учитываются только столбцы требуемого типа.
                values = prop.Values.Where((_, i) => string.Equals(prop.ValueTypes[i], p.DataType, StringComparison.OrdinalIgnoreCase)).ToList();
                if (values.Count == 0)
                {
                    check.Status = CheckStatus.Fail;
                    check.Issue = IssueKind.WrongDataType;
                    check.Actual = string.Join(", ", prop.ValueTypes.Distinct());
                    check.Message = $"тип {check.Actual} у {DescribeSourceShort(prop, target)}, IDS требует {p.DataType}";
                    return check;
                }

                candidates[prop] = values;
                continue;
            }

            candidates[prop] = values;
            if (p.DataType is null)
            {
                continue;
            }

            if (prop.IfcType is null)
            {
                if (prop.TypeOrigin != TypeOrigin.Actual)
                {
                    status = CheckStatus.Warning;
                    check.Issue = IssueKind.UnknownDataType;
                    check.Message = $"тип IFC значения {DescribeSourceShort(prop, target)} при экспорте неизвестен; IDS требует {p.DataType}";
                }

                continue;
            }

            if (string.Equals(prop.IfcType, p.DataType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (prop.TypeOrigin == TypeOrigin.Actual || options.PredictedDataTypeIsFailure)
            {
                check.Status = CheckStatus.Fail;
                check.Issue = IssueKind.WrongDataType;
                check.Actual = prop.IfcType;
                check.Message = $"тип {prop.IfcType} у {DescribeSourceShort(prop, target)}, IDS требует {p.DataType}";
                return check;
            }

            status = CheckStatus.Warning;
            check.Issue = IssueKind.PredictedDataType;
            check.Actual = prop.IfcType;
            check.Message = $"тип при экспорте будет {prop.IfcType}{(prop.TypeOrigin == TypeOrigin.PredictedAssumed ? " (предположительно)" : string.Empty)}, IDS требует {p.DataType} ({target})";
        }

        // Значение: каждое подходящее свойство должно содержать подходящее значение (для перечисляемых / списков — хотя бы одно).
        if (p.Value is not null)
        {
            foreach (var (prop, values) in candidates)
            {
                if (!values.Any(v => ValueMatcher.Matches(p.Value, v, options.IgnoreCase)))
                {
                    check.Status = CheckStatus.Fail;
                    check.Issue = IssueKind.WrongValue;
                    check.Actual = string.Join("; ", values.Select(v => v.ToString()));
                    check.Message = $"неверное значение {DescribeSourceShort(prop, target)}: факт «{check.Actual}», ожидалось {condition}";
                    return check;
                }
            }
        }

        check.Status = status;
        if (status == CheckStatus.Pass)
        {
            check.Issue = IssueKind.None;
        }

        check.Actual ??= string.Join("; ", props.SelectMany(x => x.Values).Select(v => v.ToString()));
        return check;
    }

    private static FacetCheck Absent(FacetCheck check, FacetCardinality cardinality, IssueKind kind, string message)
    {
        check.Issue = kind;
        switch (cardinality)
        {
            case FacetCardinality.Prohibited:
                check.Status = CheckStatus.Pass;
                check.Issue = IssueKind.None;
                break;
            case FacetCardinality.Optional:
                check.Status = CheckStatus.Skipped;
                check.Message = message.Replace("Требование IDS", "Необязательное требование IDS", StringComparison.Ordinal);
                break;
            default:
                check.Status = CheckStatus.Fail;
                check.Message = message;
                break;
        }

        return check;
    }

    private FacetCheck EvaluateAttribute(AttributeFacet a, int index, CheckObject obj, CheckModel model)
    {
        var check = new FacetCheck { RequirementIndex = index, Facet = a, Expected = a.Value?.ToString() ?? "обязательно заполнено, любое значение" };
        var condition = check.Expected;
        var matched = obj.Attributes.Values.Where(x => ValueMatcher.MatchesName(a.Name, x.Name)).ToList();
        check.Target = a.Name.SimpleValue ?? a.Name.ToString();

        if (matched.Count == 0)
        {
            if (!obj.AttributesComplete)
            {
                check.Status = CheckStatus.Unsupported;
                check.Issue = IssueKind.NoMapping;
                check.Message = $"атрибут IFC {check.Target} не сопоставлен, в предпроверке не определяется";
                return check;
            }

            return Absent(check, a.Cardinality, IssueKind.AttributeMissing, $"нет атрибута {check.Target}. Требование IDS: {condition}");
        }

        check.Source = string.Join(", ", matched.Select(m => m.Source).Where(s => !string.IsNullOrEmpty(s)).Distinct());
        var withValue = matched.Where(m => m.State == DataState.Value && m.Value is { IsEmpty: false }).ToList();
        var valueOk = a.Value is null ? withValue : withValue.Where(m => ValueMatcher.Matches(a.Value, m.Value!.Value, options.IgnoreCase)).ToList();

        if (a.Cardinality == FacetCardinality.Prohibited)
        {
            if (valueOk.Count == 0)
            {
                check.Status = CheckStatus.Pass;
                return check;
            }

            check.Status = CheckStatus.Fail;
            check.Issue = IssueKind.ProhibitedPresent;
            check.Actual = string.Join("; ", valueOk.Select(m => m.Value.ToString()));
            check.Message = $"атрибут {check.Target} не должен быть задан{(a.Value is null ? string.Empty : " значением " + a.Value)}";
            return check;
        }

        // Совпадение имени по ограничению: достаточно одного подходящего атрибута (IDS: «name restrictions will match any result»).
        if (valueOk.Count > 0)
        {
            check.Status = CheckStatus.Pass;
            check.Actual = string.Join("; ", valueOk.Select(m => m.Value.ToString()));
            return check;
        }

        var notReadable = matched.FirstOrDefault(m => m.State == DataState.NotReadable);
        if (notReadable is not null)
        {
            check.Status = CheckStatus.Unsupported;
            check.Issue = IssueKind.NotReadable;
            check.Message = $"атрибут {check.Target} не прочитан";
            return check;
        }

        if (withValue.Count > 0)
        {
            check.Status = CheckStatus.Fail;
            check.Issue = IssueKind.WrongValue;
            check.Actual = string.Join("; ", withValue.Select(m => m.Value.ToString()));
            check.Message = $"неверное значение атрибута {check.Target}: факт «{check.Actual}», ожидалось {condition}";
            return check;
        }

        // Значения нет. Для optional: null — допустимо, пустая строка / UNKNOWN — нарушение (атрибут задан, но пуст).
        var presentButEmpty = matched.Any(m => m.Value is not null);
        if (a.Cardinality == FacetCardinality.Optional && presentButEmpty)
        {
            check.Status = CheckStatus.Fail;
            check.Issue = IssueKind.Empty;
            check.Message = $"атрибут {check.Target} задан пустым значением. Требование IDS: {condition}";
            return check;
        }

        return Absent(check, a.Cardinality, IssueKind.Empty, $"пустой атрибут {check.Target}{(string.IsNullOrEmpty(check.Source) ? string.Empty : " (" + check.Source + ")")}. Требование IDS: {condition}");
    }

    private static string DescribeMissingSource(PropertyData p, string target) =>
        string.IsNullOrEmpty(p.Source)
            ? "нет свойства " + target
            : $"у объекта нет источника значения: {p.Source} (IFC: {target})";

    private static string DescribeSourceShort(PropertyData p, string target) =>
        string.IsNullOrEmpty(p.Source) ? target : $"{p.Source} (IFC: {target})";
}
