using System.Globalization;

namespace RengaIdsChecker.Core.Model;

public enum ValueKind
{
    String,
    Integer,
    Real,
    Boolean,

    /// <summary>IfcLogical: true / false / unknown (Bool = null).</summary>
    Logical,

    /// <summary>Ссылка на объект или составное значение: «задано», но со значением IDS не сравнивается.</summary>
    Reference,
}

/// <summary>Значение свойства или атрибута в единицах SI (как требует IDS).</summary>
public readonly record struct IfcValue(ValueKind Kind, string? Text = null, long Integer = 0, double Real = 0, bool? Bool = null)
{
    public static IfcValue FromString(string s) => new(ValueKind.String, Text: s);

    public static IfcValue FromInteger(long i) => new(ValueKind.Integer, Integer: i);

    public static IfcValue FromReal(double d) => new(ValueKind.Real, Real: d);

    public static IfcValue FromBool(bool b) => new(ValueKind.Boolean, Bool: b);

    public static IfcValue FromLogical(bool? b) => new(ValueKind.Logical, Bool: b);

    /// <summary>Пустая строка, логическое UNKNOWN — значения нет (IDS: такие значения не удовлетворяют требованию).</summary>
    public bool IsEmpty => Kind switch
    {
        ValueKind.String => string.IsNullOrEmpty(Text),
        ValueKind.Logical => Bool is null,
        ValueKind.Real => double.IsNaN(Real),
        _ => false,
    };

    public bool IsNumeric => Kind is ValueKind.Integer or ValueKind.Real;

    public double AsDouble => Kind == ValueKind.Integer ? Integer : Real;

    public override string ToString() => Kind switch
    {
        ValueKind.String => Text ?? string.Empty,
        ValueKind.Integer => Integer.ToString(CultureInfo.InvariantCulture),
        ValueKind.Real => Real.ToString("G15", CultureInfo.InvariantCulture),
        ValueKind.Boolean => Bool == true ? "true" : "false",
        ValueKind.Logical => Bool is null ? "unknown" : Bool.Value ? "true" : "false",
        ValueKind.Reference => "<ссылка>",
        _ => string.Empty,
    };
}
