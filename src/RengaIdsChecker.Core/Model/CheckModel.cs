namespace RengaIdsChecker.Core.Model;

/// <summary>Состояние данных для свойства или атрибута IFC.</summary>
public enum DataState
{
    /// <summary>Есть значение.</summary>
    Value,

    /// <summary>Свойство есть, значение не задано (null, пустая строка, UNKNOWN).</summary>
    Empty,

    /// <summary>Строка сопоставления есть, но у объекта нет источника (параметра / свойства / количества Renga).</summary>
    NoSource,

    /// <summary>Источник есть, но прочитать его предпроверка не умеет (например, параметр стиля).</summary>
    NotReadable,
}

/// <summary>Откуда известен тип IFC значения.</summary>
public enum TypeOrigin
{
    /// <summary>Тип взят из IFC-файла (режим проверки IFC).</summary>
    Actual,

    /// <summary>Тип предсказан по наблюдаемому поведению экспорта Renga (подтверждено на реальном IFC).</summary>
    PredictedVerified,

    /// <summary>Тип предсказан по аналогии, не подтверждён.</summary>
    PredictedAssumed,

    Unknown,
}

public sealed class PropertyData
{
    public required string Name { get; init; }

    public DataState State { get; set; }

    /// <summary>Тип IFC в верхнем регистре (IFCLABEL, IFCLENGTHMEASURE…).</summary>
    public string? IfcType { get; set; }

    public TypeOrigin TypeOrigin { get; set; } = TypeOrigin.Unknown;

    /// <summary>Значения в SI. Для одиночного свойства — одно значение; для перечисляемого / списка — несколько.</summary>
    public List<IfcValue> Values { get; } = new();

    /// <summary>Типы IFC по значениям (только для табличных свойств, где столбцы разных типов); иначе null.</summary>
    public List<string>? ValueTypes { get; set; }

    /// <summary>Описание источника для сообщений: «свойство Renga «Код МССК»».</summary>
    public string? Source { get; set; }

    /// <summary>Пояснение (например, почему значение не прочитано).</summary>
    public string? Note { get; set; }

    /// <summary>Свойство унаследовано от типа (IfcTypeObject / стиль Renga).</summary>
    public bool FromType { get; set; }

    public bool HasValue => State == DataState.Value && Values.Count > 0 && Values.Any(v => !v.IsEmpty);
}

public sealed class PropertySetData
{
    public required string Name { get; init; }

    public bool IsQuantitySet { get; init; }

    public List<PropertyData> Properties { get; } = new();
}

public sealed class AttributeData
{
    public required string Name { get; init; }

    public DataState State { get; set; }

    public IfcValue? Value { get; set; }

    public string? Source { get; set; }
}

public enum ClassOrigin
{
    /// <summary>Класс из IFC-файла.</summary>
    Actual,

    /// <summary>Класс по файлу сопоставления типов (однозначно).</summary>
    Predicted,

    /// <summary>Класс по файлу сопоставления, вариантов несколько — выбран основной.</summary>
    PredictedAmbiguous,

    /// <summary>Тип объекта не найден в файле сопоставления — при экспорте, вероятно, не попадёт в IFC или станет прокси.</summary>
    NotMapped,
}

/// <summary>Объект для проверки (из Renga — прогноз экспорта; из IFC — факт).</summary>
public sealed class CheckObject
{
    /// <summary>Локальный идентификатор (Renga: IModelObject.Id; IFC: номер экземпляра).</summary>
    public int Id { get; init; }

    /// <summary>Постоянный идентификатор (Renga: UniqueId; IFC: GlobalId).</summary>
    public string Key { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>Тип в исходной модели (Renga: имя типа объекта; IFC: класс).</summary>
    public string NativeType { get; init; } = string.Empty;

    /// <summary>Ключ группировки в таблице (стиль / тип).</summary>
    public string GroupKey { get; init; } = string.Empty;

    public string GroupDisplay { get; init; } = string.Empty;

    /// <summary>Класс IFC в верхнем регистре (IFCWALL) или null, если не определён.</summary>
    public string? IfcClass { get; set; }

    /// <summary>PredefinedType в верхнем регистре; при USERDEFINED — значение ObjectType / ElementType.</summary>
    public string? PredefinedType { get; set; }

    /// <summary>Значение атрибута PredefinedType как есть (USERDEFINED / NOTDEFINED / …), если отличается от <see cref="PredefinedType"/>.</summary>
    public string? PredefinedTypeRaw { get; set; }

    public ClassOrigin ClassOrigin { get; set; }

    public List<PropertySetData> PropertySets { get; } = new();

    /// <summary>Атрибуты IFC, известные для объекта. Отсутствие ключа — атрибут неизвестен.</summary>
    public Dictionary<string, AttributeData> Attributes { get; } = new(StringComparer.Ordinal);

    /// <summary>Атрибуты известны полностью (IFC-файл). Для прогноза — false: отсутствующий атрибут = «не сопоставлен».</summary>
    public bool AttributesComplete { get; init; }

    /// <summary>Свободные метки адаптера (уровень, стиль…), выводятся в отчёте.</summary>
    public Dictionary<string, string> Info { get; } = new(StringComparer.Ordinal);
}

/// <summary>Набор объектов для проверки.</summary>
public sealed class CheckModel
{
    /// <summary>Схема IFC, по которой оцениваются спецификации (Renga экспортирует только IFC4).</summary>
    public string SchemaVersion { get; init; } = "IFC4";

    /// <summary>true — данные являются прогнозом экспорта (предпроверка в Renga).</summary>
    public bool IsPrediction { get; init; }

    public string Description { get; init; } = string.Empty;

    public List<CheckObject> Objects { get; } = new();

    /// <summary>Сведения о файлах сопоставления и источнике модели — попадают в отпечаток прогона.</summary>
    public Dictionary<string, string> Fingerprint { get; } = new(StringComparer.Ordinal);
}
