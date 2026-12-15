using RengaIdsChecker.Core.Model;

namespace RengaIdsChecker.Core.Mapping;

public enum RengaValueOrigin
{
    Parameter,
    Property,
    Quantity,
}

/// <summary>Значение, прочитанное из Renga по GUID (адаптер переводит его в SI).</summary>
public sealed record RengaValue(
    RengaValueOrigin Origin,
    string SourceName,
    string TypeName,
    bool HasValue,
    IfcValue? Value,
    string? Note = null);

/// <summary>Объект Renga в виде, независимом от COM (адаптер заполняет, ядро строит прогноз экспорта).</summary>
public sealed class RengaObjectInfo
{
    public int Id { get; init; }

    public string UniqueId { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public Guid ObjectType { get; init; }

    public string ObjectTypeName { get; init; } = string.Empty;

    /// <summary>Класс IFC, задаваемый адаптером напрямую (IfcBuilding, IfcSite, IfcProject — объекты, которых нет в модели как IModelObject).</summary>
    public string? ForcedIfcClass { get; init; }

    /// <summary>Категория (двери, окна, оборудование), если известна.</summary>
    public Guid? Category { get; init; }

    public string GroupKey { get; init; } = string.Empty;

    public string GroupDisplay { get; init; } = string.Empty;

    /// <summary>Чтение параметра / свойства / количества по GUID; null — у объекта нет такого источника.</summary>
    public required Func<Guid, RengaValue?> Read { get; init; }

    public Dictionary<string, string> Info { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Прогноз IFC-представления объектов Renga по файлам сопоставления экспорта (режим «предпроверка»).
/// Класс IFC — по файлу типов, наборы и свойства — по файлу атрибутов; значения — из объекта; типы IFC — по таблице прогноза.
/// </summary>
public sealed class PreCheckModelBuilder
{
    private readonly AttributeMappingFile attributes;
    private readonly TypeMappingFile types;

    public PreCheckModelBuilder(AttributeMappingFile attributes, TypeMappingFile types)
    {
        this.attributes = attributes;
        this.types = types;
    }

    public CheckModel Build(IEnumerable<RengaObjectInfo> objects, string description, CancellationToken ct = default)
    {
        var model = new CheckModel { IsPrediction = true, SchemaVersion = "IFC4", Description = description };
        model.Fingerprint["mapping.attributes"] = attributes.Path + " sha256=" + attributes.Sha256;
        model.Fingerprint["mapping.types"] = types.Path + " sha256=" + types.Sha256;

        foreach (var o in objects)
        {
            ct.ThrowIfCancellationRequested();
            model.Objects.Add(BuildObject(o));
        }

        return model;
    }

    public CheckObject BuildObject(RengaObjectInfo o)
    {
        var (entry, ambiguous) = o.ForcedIfcClass is not null
            ? (new TypeMappingEntry(o.ForcedIfcClass, null, o.ObjectType, null), false)
            : types.Resolve(o.ObjectType, o.Category);
        var obj = new CheckObject
        {
            Id = o.Id,
            Key = o.UniqueId,
            Name = o.Name,
            NativeType = o.ObjectTypeName,
            GroupKey = string.IsNullOrEmpty(o.GroupKey) ? o.ObjectTypeName : o.GroupKey,
            GroupDisplay = string.IsNullOrEmpty(o.GroupDisplay) ? o.ObjectTypeName : o.GroupDisplay,
            IfcClass = entry?.IfcClass.ToUpperInvariant(),
            PredefinedType = entry?.PredefinedType,
            ClassOrigin = entry is null ? ClassOrigin.NotMapped : ambiguous ? ClassOrigin.PredictedAmbiguous : ClassOrigin.Predicted,
            AttributesComplete = false,
        };
        foreach (var kv in o.Info)
        {
            obj.Info[kv.Key] = kv.Value;
        }

        if (entry is null)
        {
            return obj;
        }

        // GlobalId: прогноз — сжатая форма UniqueId (подтверждено на Renga 9.3 для объектов верхнего уровня, docs/IDS_CHECKER_RESEARCH/07).
        if (Guid.TryParse(o.UniqueId, out var uid))
        {
            obj.Attributes["GlobalId"] = new AttributeData { Name = "GlobalId", State = DataState.Value, Value = IfcValue.FromString(IfcGuid.Compress(uid)), Source = "UniqueId объекта (прогноз)" };
        }

        var seenSets = new Dictionary<string, PropertySetData>(StringComparer.Ordinal);
        foreach (var (mapping, fromType) in attributes.For(entry.IfcClass, entry.PredefinedType))
        {
            foreach (var (attrName, src) in mapping.Attributes)
            {
                if (obj.Attributes.ContainsKey(attrName))
                {
                    continue;
                }

                var a = new AttributeData { Name = attrName };
                var v = ReadSource(o, src, out var note);
                if (v is null)
                {
                    a.State = note is null ? DataState.NoSource : DataState.NotReadable;
                    a.Source = note;
                }
                else
                {
                    a.Source = v.SourceName;
                    a.State = v.HasValue && v.Value is { IsEmpty: false } ? DataState.Value : DataState.Empty;
                    a.Value = v.Value;
                }

                obj.Attributes[attrName] = a;
            }

            foreach (var (setName, isQto, props) in mapping.Sets)
            {
                if (!seenSets.TryGetValue(setName, out var set))
                {
                    set = new PropertySetData { Name = setName, IsQuantitySet = isQto };
                    seenSets[setName] = set;
                    obj.PropertySets.Add(set);
                }

                foreach (var (propName, src) in props)
                {
                    if (set.Properties.Any(p => p.Name == propName))
                    {
                        continue; // экземплярное сопоставление важнее типового
                    }

                    set.Properties.Add(BuildProperty(o, propName, src, isQto, fromType));
                }
            }
        }

        return obj;
    }

    private PropertyData BuildProperty(RengaObjectInfo o, string name, MappingSource src, bool isQto, bool fromType)
    {
        var pd = new PropertyData { Name = name, FromType = fromType };
        var v = ReadSource(o, src, out var note);
        if (v is null)
        {
            pd.State = note is null ? DataState.NoSource : DataState.NotReadable;
            pd.Note = note;
            pd.Source = note is null ? $"источник {src.Raw}" : null;
            pd.TypeOrigin = TypeOrigin.Unknown;
            return pd;
        }

        pd.Source = v.SourceName;
        pd.Note = v.Note;
        var (ifcType, verified) = v.Origin switch
        {
            RengaValueOrigin.Property => RengaIfcTypePrediction.ForPropertyType(v.TypeName),
            RengaValueOrigin.Parameter => RengaIfcTypePrediction.ForParameterType(v.TypeName),
            _ => RengaIfcTypePrediction.ForQuantityType(v.TypeName, isQto),
        };
        pd.IfcType = ifcType;
        pd.TypeOrigin = verified ? TypeOrigin.PredictedVerified : TypeOrigin.PredictedAssumed;
        if (v.HasValue && v.Value is { } value && !value.IsEmpty)
        {
            pd.State = DataState.Value;
            pd.Values.Add(value);
        }
        else
        {
            pd.State = DataState.Empty;
        }

        return pd;
    }

    private static RengaValue? ReadSource(RengaObjectInfo o, MappingSource src, out string? notReadableNote)
    {
        notReadableNote = null;
        switch (src.Kind)
        {
            case MappingSourceKind.Direct:
                return o.Read(src.Id);
            case MappingSourceKind.StyleReference:
                notReadableNote = "параметр стиля (" + src.Raw + ") в предпроверке не читается";
                return null;
            case MappingSourceKind.BuiltIn:
                notReadableNote = "встроенное значение экспорта «" + src.Raw + "» в предпроверке не вычисляется";
                return null;
            default:
                notReadableNote = "неизвестный формат источника «" + src.Raw + "»";
                return null;
        }
    }
}
