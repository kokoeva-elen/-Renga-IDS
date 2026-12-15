using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RengaIdsChecker.Core.Mapping;

public enum MappingSourceKind
{
    /// <summary>«{GUID}» — параметр, свойство или количество объекта.</summary>
    Direct,

    /// <summary>«{GUID стиля}.{GUID параметра}» — параметр стиля, на который ссылается параметр объекта.</summary>
    StyleReference,

    /// <summary>Встроенное имя экспортёра (TrueNorth, RefElevation…).</summary>
    BuiltIn,

    Unknown,
}

public sealed record MappingSource(string Raw, MappingSourceKind Kind, Guid Id, Guid? Second)
{
    private static readonly Regex GuidRx = new(@"^\{?([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\}?$", RegexOptions.CultureInvariant);

    public static MappingSource Parse(string raw)
    {
        var parts = raw.Split('.');
        if (parts.Length == 1 && GuidRx.IsMatch(raw))
        {
            return new MappingSource(raw, MappingSourceKind.Direct, Guid.Parse(raw.Trim('{', '}')), null);
        }

        if (parts.Length == 2 && GuidRx.IsMatch(parts[0]) && GuidRx.IsMatch(parts[1]))
        {
            return new MappingSource(raw, MappingSourceKind.StyleReference, Guid.Parse(parts[0].Trim('{', '}')), Guid.Parse(parts[1].Trim('{', '}')));
        }

        return Regex.IsMatch(raw, @"^[A-Za-z][A-Za-z0-9_]*$")
            ? new MappingSource(raw, MappingSourceKind.BuiltIn, Guid.Empty, null)
            : new MappingSource(raw, MappingSourceKind.Unknown, Guid.Empty, null);
    }
}

/// <summary>Сопоставление для одного ключа класса IFC (IfcWall, IfcFooting.PAD_FOOTING, IfcDoorType…).</summary>
public sealed class ClassMapping
{
    public required string Key { get; init; }

    public Dictionary<string, MappingSource> Attributes { get; } = new(StringComparer.Ordinal);

    /// <summary>Набор → (свойство → источник). Порядок сохраняется как в файле.</summary>
    public List<(string Set, bool IsQuantitySet, List<(string Property, MappingSource Source)> Properties)> Sets { get; } = new();
}

/// <summary>Файл сопоставления атрибутов, наборов свойств и количеств (export_attr_qto_pset*.json, «version»: «4»).</summary>
public sealed class AttributeMappingFile
{
    public string Path { get; init; } = string.Empty;

    public string Sha256 { get; init; } = string.Empty;

    public string? Name { get; init; }

    public Dictionary<string, ClassMapping> Classes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static AttributeMappingFile Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var file = new AttributeMappingFile
        {
            Path = path,
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            Name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null,
        };

        foreach (var cls in doc.RootElement.EnumerateObject())
        {
            if (cls.Value.ValueKind != JsonValueKind.Object)
            {
                continue; // name, type, version
            }

            var cm = new ClassMapping { Key = cls.Name };
            if (cls.Value.TryGetProperty("attributes", out var attrs) && attrs.ValueKind == JsonValueKind.Object)
            {
                foreach (var a in attrs.EnumerateObject())
                {
                    if (a.Value.ValueKind == JsonValueKind.String)
                    {
                        cm.Attributes[a.Name] = MappingSource.Parse(a.Value.GetString()!);
                    }
                }
            }

            ReadSets(cls.Value, "psets", false, cm);
            ReadSets(cls.Value, "qsets", true, cm);
            file.Classes[cls.Name] = cm;
        }

        return file;
    }

    private static void ReadSets(JsonElement cls, string key, bool qto, ClassMapping cm)
    {
        if (!cls.TryGetProperty(key, out var sets) || sets.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var set in sets.EnumerateObject())
        {
            var props = new List<(string, MappingSource)>();
            if (set.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in set.Value.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.String)
                    {
                        props.Add((p.Name, MappingSource.Parse(p.Value.GetString()!)));
                    }
                }
            }

            cm.Sets.Add((set.Name, qto, props));
        }
    }

    /// <summary>Сопоставления, применимые к экземпляру класса: «Класс.ПОДТИП», «Класс», затем «КлассType» (наследуются от типа).</summary>
    public IEnumerable<(ClassMapping Mapping, bool FromType)> For(string ifcClass, string? predefined)
    {
        var name = Canonical(ifcClass);
        if (predefined is not null && Classes.TryGetValue(name + "." + predefined, out var withPredef))
        {
            yield return (withPredef, false);
        }

        if (Classes.TryGetValue(name, out var plain))
        {
            yield return (plain, false);
        }

        if (Classes.TryGetValue(name + "Type", out var type))
        {
            yield return (type, true);
        }
    }

    /// <summary>IFCWALL → IfcWall (ключи файла сопоставления записаны в CamelCase).</summary>
    public string Canonical(string ifcClass)
    {
        foreach (var k in Classes.Keys)
        {
            var baseKey = k.Split('.')[0];
            if (string.Equals(baseKey, ifcClass, StringComparison.OrdinalIgnoreCase))
            {
                return baseKey;
            }
        }

        return ifcClass;
    }
}

public sealed record TypeMappingEntry(string IfcClass, string? PredefinedType, Guid EntityType, Guid? Category);

/// <summary>Файл сопоставления типов (export_type*.json): «IfcКласс[.ПОДТИП]» → [«{тип объекта}» | «{тип}.{категория}»].</summary>
public sealed class TypeMappingFile
{
    public string Path { get; init; } = string.Empty;

    public string Sha256 { get; init; } = string.Empty;

    public List<TypeMappingEntry> Entries { get; } = new();

    public static TypeMappingFile Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var file = new TypeMappingFile { Path = path, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
        foreach (var e in doc.RootElement.EnumerateObject())
        {
            if (e.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var parts = e.Name.Split('.', 2);
            foreach (var v in e.Value.EnumerateArray())
            {
                if (v.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var src = MappingSource.Parse(v.GetString()!);
                if (src.Kind == MappingSourceKind.Direct)
                {
                    file.Entries.Add(new TypeMappingEntry(parts[0], parts.Length > 1 ? parts[1] : null, src.Id, null));
                }
                else if (src.Kind == MappingSourceKind.StyleReference)
                {
                    file.Entries.Add(new TypeMappingEntry(parts[0], parts.Length > 1 ? parts[1] : null, src.Id, src.Second));
                }
            }
        }

        return file;
    }

    /// <summary>
    /// Класс IFC для объекта Renga. Экземплярные классы предпочтительнее типовых (IfcDoor, а не IfcDoorType).
    /// При нескольких вариантах по категории без известной категории выбирается класс, не являющийся проёмом (IfcOpeningElement).
    /// </summary>
    public (TypeMappingEntry? Entry, bool Ambiguous) Resolve(Guid entityType, Guid? category)
    {
        var candidates = Entries.Where(e => e.EntityType == entityType && !e.IfcClass.EndsWith("Type", StringComparison.Ordinal)).ToList();
        if (candidates.Count == 0)
        {
            return (null, false);
        }

        if (category is not null)
        {
            var exact = candidates.FirstOrDefault(c => c.Category == category);
            if (exact is not null)
            {
                return (exact, false);
            }
        }

        var distinct = candidates.Select(c => (c.IfcClass, c.PredefinedType)).Distinct().Count();
        if (distinct == 1)
        {
            return (candidates[0], false);
        }

        var main = candidates.FirstOrDefault(c => !c.IfcClass.Equals("IfcOpeningElement", StringComparison.Ordinal)) ?? candidates[0];
        return (main, true);
    }

    /// <summary>Типовой класс (IfcDoorType.DOOR) для стиля, если сопоставлен.</summary>
    public TypeMappingEntry? ResolveType(Guid styleEntityType) =>
        Entries.FirstOrDefault(e => e.EntityType == styleEntityType && e.IfcClass.EndsWith("Type", StringComparison.Ordinal));
}

/// <summary>
/// Прогноз типа IFC, который запишет экспорт Renga для значения данного вида.
/// «Подтверждено» — по реальному экспорту Renga 9.3 (House.ifc, docs/IDS_CHECKER_RESEARCH/13, раздел 3).
/// </summary>
public static class RengaIfcTypePrediction
{
    public static (string IfcType, bool Verified) ForPropertyType(string propertyType) => propertyType switch
    {
        "String" => ("IFCLABEL", true),
        "Boolean" => ("IFCBOOLEAN", true),
        "Length" => ("IFCNONNEGATIVELENGTHMEASURE", true),
        "Area" => ("IFCAREAMEASURE", true),
        "Volume" => ("IFCVOLUMEMEASURE", true),
        "Mass" => ("IFCMASSMEASURE", true),
        "Angle" => ("IFCPLANEANGLEMEASURE", true),
        "Integer" => ("IFCINTEGER", true),
        "Double" => ("IFCREAL", false),
        "Enumeration" => ("IFCLABEL", false),
        "Logical" => ("IFCLOGICAL", false),
        _ => ("IFCLABEL", false),
    };

    public static (string IfcType, bool Verified) ForParameterType(string parameterType) => parameterType switch
    {
        "String" => ("IFCLABEL", true),
        "Bool" => ("IFCBOOLEAN", true),
        "Int" => ("IFCINTEGER", true),
        "Length" => ("IFCNONNEGATIVELENGTHMEASURE", true),
        "Angle" => ("IFCPLANEANGLEMEASURE", true),
        "Area" => ("IFCAREAMEASURE", false),
        "Volume" => ("IFCVOLUMEMEASURE", false),
        "Mass" => ("IFCMASSMEASURE", false),
        "Density" => ("IFCMASSDENSITYMEASURE", false),
        "ThermalConductivity" => ("IFCTHERMALCONDUCTIVITYMEASURE", false),
        "Temperature" => ("IFCTHERMODYNAMICTEMPERATUREMEASURE", false),
        "Pressure" => ("IFCPRESSUREMEASURE", false),
        "Voltage" => ("IFCELECTRICVOLTAGEMEASURE", false),
        "Elevation" => ("IFCLENGTHMEASURE", false),
        "Double" => ("IFCREAL", false),
        "AppDefinedEnum" or "UserDefinedEnum" => ("IFCLABEL", false),
        "IntID" => ("IFCLABEL", false),
        _ => ("IFCLABEL", false),
    };

    /// <summary>Количество в наборе Qto_* — тип меры; в обычном наборе — как свойство той же размерности.</summary>
    public static (string IfcType, bool Verified) ForQuantityType(string quantityType, bool inQuantitySet) => quantityType switch
    {
        // В наборе Qto_* тип задан схемой IFC (IfcQuantityLength.LengthValue : IfcLengthMeasure и т. д.).
        "Length" or "Elevation" => (inQuantitySet ? "IFCLENGTHMEASURE" : "IFCNONNEGATIVELENGTHMEASURE", true),
        "Area" => ("IFCAREAMEASURE", true),
        "Volume" => ("IFCVOLUMEMEASURE", true),
        "Mass" => ("IFCMASSMEASURE", true),
        "Count" => (inQuantitySet ? "IFCCOUNTMEASURE" : "IFCINTEGER", inQuantitySet),
        "Angle" => ("IFCPLANEANGLEMEASURE", false),
        _ => ("IFCREAL", false),
    };

    public static string Describe(Guid id) => "{" + id.ToString("D", CultureInfo.InvariantCulture) + "}";
}
