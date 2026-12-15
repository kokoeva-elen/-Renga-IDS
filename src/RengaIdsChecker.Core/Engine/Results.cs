using RengaIdsChecker.Core.Ids;
using RengaIdsChecker.Core.Model;

namespace RengaIdsChecker.Core.Engine;

/// <summary>Статус отдельной проверки (объект × фасет-требование).</summary>
public enum CheckStatus
{
    /// <summary>Требование выполнено.</summary>
    Pass,

    /// <summary>Требование нарушено.</summary>
    Fail,

    /// <summary>Необязательное (optional) свойство не заполнено — допустимо.</summary>
    Skipped,

    /// <summary>Требование выполнено, но есть замечание прогноза (например, тип при экспорте не совпадёт).</summary>
    Warning,

    /// <summary>Проверка этого фасета не поддерживается — НЕ считается выполненной.</summary>
    Unsupported,

    /// <summary>Проверка не выполнена из-за ошибки — НЕ считается выполненной.</summary>
    Error,
}

public enum IssueKind
{
    None,
    NoMapping,
    NoPropertySet,
    NoSource,
    NotReadable,
    Empty,
    WrongValue,
    WrongDataType,
    PredictedDataType,
    UnknownDataType,
    ProhibitedPresent,
    WrongEntity,
    AttributeMissing,
    UnsupportedFacet,
    ProhibitedObject,
    Error,
}

public sealed class FacetCheck
{
    public required int RequirementIndex { get; init; }

    public required Facet Facet { get; init; }

    public CheckStatus Status { get; set; }

    public IssueKind Issue { get; set; }

    /// <summary>Готовое сообщение для пользователя.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Свойство / атрибут IFC (RusSet_Common.RUS_Name).</summary>
    public string? Target { get; set; }

    /// <summary>Источник в Renga (свойство / параметр), если известен.</summary>
    public string? Source { get; set; }

    public string? Expected { get; set; }

    public string? Actual { get; set; }
}

public sealed class ObjectResult
{
    public required CheckObject Object { get; init; }

    public List<FacetCheck> Checks { get; } = new();

    public CheckStatus Status =>
        Checks.Any(c => c.Status == CheckStatus.Fail) ? CheckStatus.Fail
        : Checks.Any(c => c.Status == CheckStatus.Error) ? CheckStatus.Error
        : Checks.Any(c => c.Status == CheckStatus.Unsupported) ? CheckStatus.Unsupported
        : Checks.Any(c => c.Status == CheckStatus.Warning) ? CheckStatus.Warning
        : CheckStatus.Pass;
}

/// <summary>Итог спецификации. Неподдерживаемое и ошибка никогда не превращаются в Pass.</summary>
public enum SpecStatus
{
    Pass,
    Fail,

    /// <summary>Optional-спецификация без применимых объектов (по IDS — выполнена, но ничего не проверено).</summary>
    NotApplicable,

    /// <summary>ifcVersion спецификации не включает схему модели.</summary>
    Skipped,

    /// <summary>Спецификация признана недопустимой при аудите IDS.</summary>
    InvalidIds,

    /// <summary>Применимость или все требования не поддерживаются.</summary>
    Unsupported,

    /// <summary>Часть проверок не выполнена (ошибка / не поддерживается), нарушений нет.</summary>
    Partial,

    Error,
}

public sealed class SpecResult
{
    public required Specification Specification { get; init; }

    public SpecStatus Status { get; set; }

    public List<ObjectResult> Objects { get; } = new();

    public List<string> Notes { get; } = new();

    /// <summary>Сколько объектов модели имеют класс из фасета entity применимости (без учёта остальных фасетов).</summary>
    public int ObjectsOfClass { get; set; }

    /// <summary>Сколько объектов не удалось отнести к применимым / неприменимым (фасет применимости не поддерживается).</summary>
    public int UnknownApplicability { get; set; }

    public int ApplicableCount => Objects.Count;

    public int ObjectsPassed => Objects.Count(o => o.Status is CheckStatus.Pass or CheckStatus.Warning);

    public int ChecksTotal => Objects.Sum(o => o.Checks.Count);

    public int Count(CheckStatus s) => Objects.Sum(o => o.Checks.Count(c => c.Status == s));
}

public enum OverallStatus
{
    Pass,
    Fail,

    /// <summary>Нарушений нет, но часть проверок не выполнена.</summary>
    Incomplete,

    /// <summary>IDS не прошёл проверку XML / XSD — модель не проверялась.</summary>
    IdsInvalid,
}

public sealed class CheckRun
{
    public required IdsLoadResult Ids { get; init; }

    public required CheckModel Model { get; init; }

    public List<SpecResult> Specifications { get; } = new();

    public DateTimeOffset StartedAt { get; init; }

    public TimeSpan Duration { get; set; }

    public string EngineName { get; init; } = "RengaIdsChecker.Core";

    public string EngineVersion { get; init; } = typeof(CheckRun).Assembly.GetName().Version?.ToString() ?? "0";

    public OverallStatus Overall =>
        !Ids.CanRun ? OverallStatus.IdsInvalid
        : Specifications.Any(s => s.Status is SpecStatus.Fail or SpecStatus.InvalidIds) ? OverallStatus.Fail
        : Specifications.Any(s => s.Status is SpecStatus.Error or SpecStatus.Unsupported or SpecStatus.Partial) ? OverallStatus.Incomplete
        : OverallStatus.Pass;

    public int Count(CheckStatus s) => Specifications.Sum(x => x.Count(s));
}
