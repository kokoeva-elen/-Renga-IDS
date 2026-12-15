using System.Globalization;
using RengaIdsChecker.Core.Ids;
using RengaIdsChecker.Core.Model;

namespace RengaIdsChecker.Core.Matching;

/// <summary>
/// Сопоставление значения модели со значением IDS по правилам IDS 1.0:
/// строки — с учётом регистра; числа с плавающей точкой — с допуском (v − |v|ε − ε) ≤ x ≤ (v + |v|ε + ε), ε = 1e-6;
/// границы диапазонов — без допуска; шаблоны и длина — только для строк; несколько xs:pattern — «ИЛИ» (как в XML Schema).
/// </summary>
public static class ValueMatcher
{
    public const double Epsilon = 1e-6;

    /// <summary>Совпадение имени (класс IFC, набор, свойство, атрибут) — строковое сравнение.</summary>
    public static bool MatchesName(IdsValue expected, string actual, bool ignoreCase = false)
    {
        if (expected.SimpleValue is not null)
        {
            return string.Equals(expected.SimpleValue, actual, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        return expected.Restriction is null || MatchesRestriction(expected.Restriction, IfcValue.FromString(actual), ignoreCase);
    }

    public static bool Matches(IdsValue expected, IfcValue actual, bool ignoreCase = false)
    {
        if (actual.IsEmpty)
        {
            return false;
        }

        if (expected.SimpleValue is not null)
        {
            return EqualsLiteral(expected.SimpleValue, actual, ignoreCase);
        }

        return expected.Restriction is null || MatchesRestriction(expected.Restriction, actual, ignoreCase);
    }

    public static bool MatchesRestriction(IdsRestriction r, IfcValue actual, bool ignoreCase = false)
    {
        if (r.Enumeration.Count > 0 && !r.Enumeration.Any(e => EqualsLiteral(e, actual, ignoreCase)))
        {
            return false;
        }

        if (r.Patterns.Count > 0)
        {
            if (actual.Kind != ValueKind.String || actual.Text is null)
            {
                return false;
            }

            var text = actual.Text;
            var any = r.Patterns.Any(p =>
            {
                var t = XsdPattern.Translate(p);
                if (t.Regex is null)
                {
                    return false;
                }

                return ignoreCase
                    ? new System.Text.RegularExpressions.Regex(t.Regex.ToString(), t.Regex.Options | System.Text.RegularExpressions.RegexOptions.IgnoreCase).IsMatch(text)
                    : t.Regex.IsMatch(text);
            });
            if (!any)
            {
                return false;
            }
        }

        if (r.HasBounds)
        {
            if (!actual.IsNumeric)
            {
                return false;
            }

            var x = actual.AsDouble;
            if (r.MinInclusive is not null && !(TryParseDouble(r.MinInclusive, out var a) && x >= a))
            {
                return false;
            }

            if (r.MaxInclusive is not null && !(TryParseDouble(r.MaxInclusive, out var b) && x <= b))
            {
                return false;
            }

            if (r.MinExclusive is not null && !(TryParseDouble(r.MinExclusive, out var c) && x > c))
            {
                return false;
            }

            if (r.MaxExclusive is not null && !(TryParseDouble(r.MaxExclusive, out var d) && x < d))
            {
                return false;
            }
        }

        if (r.HasLength)
        {
            if (actual.Kind != ValueKind.String || actual.Text is null)
            {
                return false;
            }

            var len = new System.Globalization.StringInfo(actual.Text).LengthInTextElements;
            if (r.Length is not null && len != r.Length)
            {
                return false;
            }

            if (r.MinLength is not null && len < r.MinLength)
            {
                return false;
            }

            if (r.MaxLength is not null && len > r.MaxLength)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Сравнение литерала IDS (строка из XML) со значением модели с приведением к типу значения модели.</summary>
    public static bool EqualsLiteral(string literal, IfcValue actual, bool ignoreCase = false)
    {
        switch (actual.Kind)
        {
            case ValueKind.String:
                return string.Equals(literal, actual.Text, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            case ValueKind.Integer:
                // Целое сравнивается только с целым литералом: «42.0» для целого — не совпадение (тест IDS integers_cannot_be_expressed_as_floating_point_numbers).
                return long.TryParse(literal.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var li) && li == actual.Integer;
            case ValueKind.Real:
                return TryParseDouble(literal, out var dr) && WithinTolerance(dr, actual.Real);
            case ValueKind.Boolean:
            case ValueKind.Logical:
                if (actual.Bool is null)
                {
                    return false;
                }

                return literal switch
                {
                    "true" or "1" => actual.Bool.Value,
                    "false" or "0" => !actual.Bool.Value,
                    _ => false,
                };
            default:
                return false;
        }
    }

    /// <summary>Равенство чисел с допуском IDS (границы включены).</summary>
    public static bool WithinTolerance(double expected, double actual)
    {
        // Запас 1e-9 от допуска компенсирует погрешность вычисления самих границ в double (значение на границе — «равно»).
        var delta = (Math.Abs(expected) * Epsilon + Epsilon) * (1 + 1e-9);
        return actual >= expected - delta && actual <= expected + delta;
    }

    public static bool TryParseDouble(string s, out double d) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d) && !double.IsInfinity(d);
}
