using System.Globalization;
using System.Text;

namespace RengaIdsChecker.Core.Ids;

/// <summary>Кардинальность фасета-требования (IDS 1.0: required / optional / prohibited).</summary>
public enum FacetCardinality
{
    Required,
    Optional,
    Prohibited,
}

/// <summary>Кардинальность спецификации, выведенная из minOccurs / maxOccurs применимости.</summary>
public enum SpecificationCardinality
{
    /// <summary>minOccurs ≥ 1, maxOccurs ≠ 0: хотя бы один применимый объект обязателен.</summary>
    Required,

    /// <summary>minOccurs = 0, maxOccurs ≠ 0: применимых объектов может не быть.</summary>
    Optional,

    /// <summary>maxOccurs = 0: применимых объектов быть не должно.</summary>
    Prohibited,
}

public enum FacetKind
{
    Entity,
    Attribute,
    Property,
    Classification,
    Material,
    PartOf,
}

/// <summary>Ограничение xs:restriction внутри значения IDS.</summary>
public sealed class IdsRestriction
{
    public string? Base { get; init; }

    public List<string> Enumeration { get; } = new();

    public List<string> Patterns { get; } = new();

    public string? MinInclusive { get; set; }

    public string? MaxInclusive { get; set; }

    public string? MinExclusive { get; set; }

    public string? MaxExclusive { get; set; }

    public int? Length { get; set; }

    public int? MinLength { get; set; }

    public int? MaxLength { get; set; }

    public bool HasBounds => MinInclusive is not null || MaxInclusive is not null || MinExclusive is not null || MaxExclusive is not null;

    public bool HasLength => Length is not null || MinLength is not null || MaxLength is not null;

    public override string ToString()
    {
        var parts = new List<string>();
        if (Enumeration.Count > 0)
        {
            parts.Add("одно из: " + string.Join(", ", Enumeration));
        }

        if (Patterns.Count > 0)
        {
            parts.Add("шаблон: " + string.Join(" | ", Patterns));
        }

        if (MinInclusive is not null)
        {
            parts.Add(">= " + MinInclusive);
        }

        if (MinExclusive is not null)
        {
            parts.Add("> " + MinExclusive);
        }

        if (MaxInclusive is not null)
        {
            parts.Add("<= " + MaxInclusive);
        }

        if (MaxExclusive is not null)
        {
            parts.Add("< " + MaxExclusive);
        }

        if (Length is not null)
        {
            parts.Add("длина = " + Length.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (MinLength is not null)
        {
            parts.Add("длина >= " + MinLength.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (MaxLength is not null)
        {
            parts.Add("длина <= " + MaxLength.Value.ToString(CultureInfo.InvariantCulture));
        }

        return parts.Count == 0 ? "любое значение" : string.Join("; ", parts);
    }
}

/// <summary>Значение IDS: simpleValue или xs:restriction (ровно одно из двух).</summary>
public sealed class IdsValue
{
    public string? SimpleValue { get; init; }

    public IdsRestriction? Restriction { get; init; }

    public static IdsValue Simple(string value) => new() { SimpleValue = value };

    public override string ToString() => SimpleValue is not null ? "\"" + SimpleValue + "\"" : Restriction?.ToString() ?? "любое значение";
}

public abstract class Facet
{
    public abstract FacetKind Kind { get; }

    public FacetCardinality Cardinality { get; init; } = FacetCardinality.Required;

    public string? Instructions { get; init; }

    /// <summary>Номер строки в IDS-файле (для диагностики).</summary>
    public int Line { get; init; }

    public abstract string Describe();
}

public sealed class EntityFacet : Facet
{
    public override FacetKind Kind => FacetKind.Entity;

    public required IdsValue Name { get; init; }

    public IdsValue? PredefinedType { get; init; }

    public override string Describe() =>
        PredefinedType is null ? $"класс IFC {Name}" : $"класс IFC {Name}, PredefinedType {PredefinedType}";
}

public sealed class AttributeFacet : Facet
{
    public override FacetKind Kind => FacetKind.Attribute;

    public required IdsValue Name { get; init; }

    public IdsValue? Value { get; init; }

    public override string Describe() => Value is null ? $"атрибут {Name} заполнен" : $"атрибут {Name} = {Value}";
}

public sealed class PropertyFacet : Facet
{
    public override FacetKind Kind => FacetKind.Property;

    public required IdsValue PropertySet { get; init; }

    public required IdsValue BaseName { get; init; }

    public IdsValue? Value { get; init; }

    public string? DataType { get; init; }

    public string? Uri { get; init; }

    public override string Describe()
    {
        var sb = new StringBuilder();
        sb.Append(PropertySet.SimpleValue ?? PropertySet.ToString()).Append('.').Append(BaseName.SimpleValue ?? BaseName.ToString());
        if (DataType is not null)
        {
            sb.Append(" (").Append(DataType).Append(')');
        }

        sb.Append(Value is null ? ": обязательно заполнено, любое значение" : ": " + Value);
        return sb.ToString();
    }
}

public sealed class ClassificationFacet : Facet
{
    public override FacetKind Kind => FacetKind.Classification;

    public IdsValue? System { get; init; }

    public IdsValue? Value { get; init; }

    public string? Uri { get; init; }

    public override string Describe() => $"классификация {System?.ToString() ?? "любая"}" + (Value is null ? string.Empty : $" = {Value}");
}

public sealed class MaterialFacet : Facet
{
    public override FacetKind Kind => FacetKind.Material;

    public IdsValue? Value { get; init; }

    public string? Uri { get; init; }

    public override string Describe() => Value is null ? "материал задан" : $"материал {Value}";
}

public sealed class PartOfFacet : Facet
{
    public override FacetKind Kind => FacetKind.PartOf;

    public required EntityFacet Entity { get; init; }

    public string? Relation { get; init; }

    public override string Describe() => $"входит в {Entity.Describe()}" + (Relation is null ? string.Empty : $" ({Relation})");
}

public sealed class Specification
{
    public required string Name { get; init; }

    public int Index { get; init; }

    public string? Identifier { get; init; }

    public string? Description { get; init; }

    public string? Instructions { get; init; }

    public IReadOnlyList<string> IfcVersions { get; init; } = Array.Empty<string>();

    public int MinOccurs { get; init; } = 1;

    /// <summary>null — unbounded.</summary>
    public int? MaxOccurs { get; init; }

    public List<Facet> Applicability { get; } = new();

    public List<Facet> Requirements { get; } = new();

    public int Line { get; init; }

    public SpecificationCardinality Cardinality =>
        MaxOccurs == 0 ? SpecificationCardinality.Prohibited
        : MinOccurs > 0 ? SpecificationCardinality.Required
        : SpecificationCardinality.Optional;

    /// <summary>Имя спецификации в одну строку (в IDS АГР имена содержат переводы строк).</summary>
    public string DisplayName => string.Join(" ", Name.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
}

public sealed class IdsDocument
{
    public required string Title { get; init; }

    public string? Version { get; init; }

    public string? Author { get; init; }

    public string? Date { get; init; }

    public string? Description { get; init; }

    public string? Purpose { get; init; }

    public string? SourcePath { get; init; }

    public string Sha256 { get; init; } = string.Empty;

    public List<Specification> Specifications { get; } = new();

    public int RequirementCount => Specifications.Sum(s => s.Requirements.Count);
}
