namespace RengaIdsChecker.Core.Ids;

public enum DiagnosticSeverity
{
    Error,
    Warning,
    Info,
}

public enum DiagnosticKind
{
    /// <summary>Файл не читается как XML.</summary>
    Xml,

    /// <summary>Нарушение схемы IDS 1.0 (XSD).</summary>
    Xsd,

    /// <summary>Семантически недопустимый IDS (правила стандарта сверх XSD).</summary>
    Audit,

    /// <summary>Конструкция вне стандарта, которую плагин может обработать с оговоркой.</summary>
    Compatibility,
}

/// <summary>Сообщение о самом IDS-файле. Никогда не смешивается с нарушениями модели.</summary>
public sealed record IdsDiagnostic(
    DiagnosticSeverity Severity,
    DiagnosticKind Kind,
    string Message,
    int? Line = null,
    int? Column = null,
    int? SpecificationIndex = null)
{
    public override string ToString()
    {
        var where = Line is null ? string.Empty : $" (строка {Line}{(Column is null ? string.Empty : ", поз. " + Column)})";
        return $"[{Kind}] {Message}{where}";
    }
}

public sealed class IdsLoadResult
{
    public IdsDocument? Document { get; init; }

    public List<IdsDiagnostic> Diagnostics { get; } = new();

    /// <summary>Документ разобран и не содержит ошибок XML / XSD (аудит может пометить отдельные спецификации).</summary>
    public bool CanRun => Document is not null && !Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && d.Kind is DiagnosticKind.Xml or DiagnosticKind.Xsd);

    /// <summary>Индексы спецификаций, признанных недопустимыми аудитом.</summary>
    public HashSet<int> InvalidSpecifications { get; } = new();
}
