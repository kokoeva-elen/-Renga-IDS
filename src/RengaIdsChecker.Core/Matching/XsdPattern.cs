using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace RengaIdsChecker.Core.Matching;

/// <summary>Результат перевода шаблона XML Schema в регулярное выражение .NET.</summary>
public sealed record XsdPatternTranslation(string Original, Regex? Regex, string? Error, string? CompatibilityNote);

/// <summary>
/// Перевод регулярных выражений XML Schema (xs:pattern) в .NET.
/// Отличия XSD от .NET: шаблон неявно привязан к началу и концу значения; символы ^ и $ — обычные символы;
/// «.» не совпадает с \r и \n; есть классы \i, \I, \c, \C; нет (?…), ленивых кванторов, обратных ссылок и \b.
/// Вычитание классов [a-z-[aeiou]] и блоки \p{Is…} в .NET работают так же.
/// </summary>
public static class XsdPattern
{
    private const string NameStartChar = @":A-Z_a-zÀ-ÖØ-öø-˿Ͱ-ͽͿ-῿‌-‍⁰-↏Ⰰ-⿯、-퟿豈-﷏ﷰ-�";
    private const string NameCharExtra = @"\-.0-9·̀-ͯ‿-⁀";

    private static readonly ConcurrentDictionary<string, XsdPatternTranslation> Cache = new(StringComparer.Ordinal);

    public static XsdPatternTranslation Translate(string pattern) => Cache.GetOrAdd(pattern, TranslateCore);

    public static bool IsFullMatch(string pattern, string value)
    {
        var t = Translate(pattern);
        return t.Regex is not null && t.Regex.IsMatch(value);
    }

    private static XsdPatternTranslation TranslateCore(string pattern)
    {
        string? note = null;
        var source = pattern;

        // Незахватывающая группа (?:…) не входит в синтаксис XSD, но встречается в IDS на практике (см. R-18).
        // Без обратных ссылок (их в XSD нет) замена «(?:» на «(» не меняет множество совпадений.
        if (source.Contains("(?:", StringComparison.Ordinal))
        {
            source = source.Replace("(?:", "(", StringComparison.Ordinal);
            note = "шаблон содержит «(?:…)», которого нет в регулярных выражениях XML Schema; группа прочитана как обычная «(…)»";
        }

        var sb = new StringBuilder(source.Length + 16);
        var classDepth = 0;
        for (var i = 0; i < source.Length; i++)
        {
            var ch = source[i];
            if (ch == '\\')
            {
                if (i + 1 >= source.Length)
                {
                    return new XsdPatternTranslation(pattern, null, "шаблон оканчивается одиночной «\\»", note);
                }

                var next = source[++i];
                switch (next)
                {
                    case 'i':
                        sb.Append(classDepth > 0 ? NameStartChar : "[" + NameStartChar + "]");
                        break;
                    case 'I':
                        if (classDepth > 0)
                        {
                            return new XsdPatternTranslation(pattern, null, "\\I внутри класса символов не поддерживается", note);
                        }

                        sb.Append("[^" + NameStartChar + "]");
                        break;
                    case 'c':
                        sb.Append(classDepth > 0 ? NameStartChar + NameCharExtra : "[" + NameStartChar + NameCharExtra + "]");
                        break;
                    case 'C':
                        if (classDepth > 0)
                        {
                            return new XsdPatternTranslation(pattern, null, "\\C внутри класса символов не поддерживается", note);
                        }

                        sb.Append("[^" + NameStartChar + NameCharExtra + "]");
                        break;
                    case 'b':
                    case 'B':
                    case 'A':
                    case 'z':
                    case 'Z':
                    case 'G':
                    case 'k':
                    case '1':
                    case '2':
                    case '3':
                    case '4':
                    case '5':
                    case '6':
                    case '7':
                    case '8':
                    case '9':
                        return new XsdPatternTranslation(pattern, null, $"«\\{next}» не входит в регулярные выражения XML Schema", note);
                    default:
                        sb.Append('\\').Append(next);
                        break;
                }

                continue;
            }

            if (classDepth > 0)
            {
                if (ch == '[')
                {
                    classDepth++;
                }
                else if (ch == ']')
                {
                    classDepth--;
                }

                sb.Append(ch);
                continue;
            }

            switch (ch)
            {
                case '[':
                    classDepth++;
                    sb.Append(ch);
                    break;
                case '.':
                    sb.Append(@"[^\n\r]");
                    break;
                case '^':
                case '$':
                    sb.Append('\\').Append(ch);
                    break;
                case '(':
                    if (i + 1 < source.Length && source[i + 1] == '?')
                    {
                        return new XsdPatternTranslation(pattern, null, "конструкции «(?…)» не входят в регулярные выражения XML Schema", note);
                    }

                    sb.Append(ch);
                    break;
                case '?':
                case '*':
                case '+':
                case '}':
                    sb.Append(ch);
                    if (i + 1 < source.Length && (source[i + 1] == '?' || source[i + 1] == '+'))
                    {
                        return new XsdPatternTranslation(pattern, null, "ленивые и сверхжадные кванторы не входят в регулярные выражения XML Schema", note);
                    }

                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        if (classDepth != 0)
        {
            return new XsdPatternTranslation(pattern, null, "не закрыт класс символов «[…]»", note);
        }

        try
        {
            var regex = new Regex(@"\A(?:" + sb + @")\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            return new XsdPatternTranslation(pattern, regex, null, note);
        }
        catch (ArgumentException ex)
        {
            return new XsdPatternTranslation(pattern, null, ex.Message, note);
        }
    }
}
