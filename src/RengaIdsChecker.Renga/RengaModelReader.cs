using System.Reflection;
using Renga;
using RengaIdsChecker.Core.Mapping;
using RengaIdsChecker.Core.Model;

namespace RengaIdsChecker.Renga;

public enum CheckScope
{
    WholeModel,
    VisibleInActiveView,
    Selected,
}

/// <summary>
/// Чтение объектов модели Renga для предпроверки. Используются только члены API ≤ 2.46
/// (плагин работает в Renga 8.x–9.4). Все вызовы — из главного потока Renga.
/// </summary>
public sealed class RengaModelReader
{
    private static readonly Lazy<Dictionary<Guid, string>> TypeNames = new(LoadTypeNames);

    private readonly IApplication app;

    public RengaModelReader(IApplication app) => this.app = app;

    public static string TypeName(Guid type) => TypeNames.Value.TryGetValue(type, out var n) ? n : type.ToString("B");

    /// <summary>Идентификаторы объектов области проверки.</summary>
    public int[] ScopeIds(CheckScope scope)
    {
        switch (scope)
        {
            case CheckScope.Selected:
                return app.Selection.GetSelectedObjects() ?? Array.Empty<int>();
            case CheckScope.VisibleInActiveView:
                if (app.ActiveView is IModelView view)
                {
                    return view.GetVisibleObjects() ?? Array.Empty<int>();
                }

                return Array.Empty<int>();
            default:
                return app.Project.Model.GetObjects().GetIds() ?? Array.Empty<int>();
        }
    }

    public IEnumerable<RengaObjectInfo> Read(CheckScope scope, bool includeProjectEntities)
    {
        var project = app.Project;
        var objects = project.Model.GetObjects();
        foreach (var id in ScopeIds(scope))
        {
            var obj = objects.GetById(id);
            if (obj is null)
            {
                continue;
            }

            yield return FromModelObject(obj);
        }

        if (includeProjectEntities)
        {
            var building = project.BuildingInfo;
            if (building is not null)
            {
                yield return FromInfo("IfcBuilding", "Здание", building.UniqueIdS, building.Name ?? string.Empty, building.GetProperties());
            }

            var site = project.SiteInfo;
            if (site is not null)
            {
                yield return FromInfo("IfcSite", "Участок", site.UniqueIdS, site.Name ?? string.Empty, site.GetProperties());
            }

            var info = project.ProjectInfo;
            if (info is not null)
            {
                yield return FromInfo("IfcProject", "Проект", info.UniqueIdS, info.Name ?? string.Empty, info.GetProperties());
            }
        }
    }

    private static RengaObjectInfo FromModelObject(IModelObject obj)
    {
        var type = obj.ObjectType;
        var typeName = TypeName(type);
        var name = obj.Name ?? string.Empty;
        IParameterContainer? parameters = null;
        IPropertyContainer? properties = null;
        IQuantityContainer? quantities = null;

        var info = new RengaObjectInfo
        {
            Id = obj.Id,
            UniqueId = obj.UniqueIdS ?? string.Empty,
            Name = name,
            ObjectType = type,
            ObjectTypeName = typeName,
            // Группа как в таблице референса («элементы одного типа»): тип объекта + имя (в Renga имя обычно включает стиль).
            GroupKey = typeName + "|" + name,
            GroupDisplay = string.IsNullOrEmpty(name) ? typeName : name,
            Read = g =>
            {
                parameters ??= obj.GetParameters();
                if (parameters is not null && parameters.Contains(g))
                {
                    return ReadParameter(parameters.Get(g));
                }

                properties ??= obj.GetProperties();
                if (properties is not null && properties.Contains(g))
                {
                    return ReadProperty(properties.Get(g));
                }

                quantities ??= obj.GetQuantities();
                if (quantities is not null && quantities.Contains(g))
                {
                    return ReadQuantity(quantities.Get(g));
                }

                return null;
            },
        };
        info.Info["Тип Renga"] = typeName;
        return info;
    }

    private static RengaObjectInfo FromInfo(string ifcClass, string display, string uniqueId, string name, IPropertyContainer? properties) => new()
    {
        Id = 0,
        UniqueId = uniqueId ?? string.Empty,
        Name = string.IsNullOrEmpty(name) ? display : name,
        ObjectTypeName = display,
        ForcedIfcClass = ifcClass,
        GroupKey = ifcClass,
        GroupDisplay = display,
        Read = g => properties is not null && properties.Contains(g) ? ReadProperty(properties.Get(g)) : null,
    };

    public static RengaValue ReadParameter(IParameter p)
    {
        var def = p.Definition;
        var ptype = def?.ParameterType ?? ParameterType.ParameterType_Undefined;
        var typeName = ptype.ToString().Replace("ParameterType_", string.Empty, StringComparison.Ordinal);
        var source = $"параметр «{def?.Text ?? def?.Name ?? p.IdS}»";
        if (!p.HasValue)
        {
            return new RengaValue(RengaValueOrigin.Parameter, source, typeName, false, null);
        }

        string? note = null;
        IfcValue value;
        switch (p.ValueType)
        {
            case ParameterValueType.ParameterValueType_Bool:
                value = IfcValue.FromBool(p.GetBoolValue());
                break;
            case ParameterValueType.ParameterValueType_Int:
                var i = p.GetIntValue();
                var items = ptype is ParameterType.ParameterType_AppDefinedEnum or ParameterType.ParameterType_UserDefinedEnum ? def?.EnumerationItemTexts : null;
                value = items is not null && i >= 0 && i < items.Length ? IfcValue.FromString(items[i]) : IfcValue.FromInteger(i);
                break;
            case ParameterValueType.ParameterValueType_Double:
                var d = p.GetDoubleValue();
                if (ptype is ParameterType.ParameterType_Length or ParameterType.ParameterType_Elevation)
                {
                    d /= 1000.0; // параметры длины в API — в мм (how-to-parameters: WallHeight +1000 = 1 м)
                }
                else if (ptype is not ParameterType.ParameterType_Double)
                {
                    note = "единица параметра в API не документирована, значение не переведено в SI";
                }

                value = IfcValue.FromReal(d);
                break;
            case ParameterValueType.ParameterValueType_String:
                value = IfcValue.FromString(p.GetStringValue() ?? string.Empty);
                break;
            default:
                return new RengaValue(RengaValueOrigin.Parameter, source, typeName, false, null, "тип значения параметра не определён");
        }

        return new RengaValue(RengaValueOrigin.Parameter, source, typeName, true, value, note);
    }

    public static RengaValue ReadProperty(IProperty p)
    {
        var t = p.Type;
        var typeName = t.ToString().Replace("PropertyType_", string.Empty, StringComparison.Ordinal);
        var source = $"свойство «{p.Name}»";
        if (!p.HasValue())
        {
            return new RengaValue(RengaValueOrigin.Property, source, typeName, false, null);
        }

        IfcValue? v = t switch
        {
            PropertyType.PropertyType_String => IfcValue.FromString(p.GetStringValue() ?? string.Empty),
            PropertyType.PropertyType_Enumeration => IfcValue.FromString(p.GetEnumerationValue() ?? string.Empty),
            PropertyType.PropertyType_Boolean => IfcValue.FromBool(p.GetBooleanValue()),
            PropertyType.PropertyType_Logical => p.GetLogicalValue() switch
            {
                Logical.Logical_True => IfcValue.FromLogical(true),
                Logical.Logical_False => IfcValue.FromLogical(false),
                _ => IfcValue.FromLogical(null),
            },
            PropertyType.PropertyType_Integer => IfcValue.FromInteger(p.GetIntegerValue()),
            PropertyType.PropertyType_Double => IfcValue.FromReal(p.GetDoubleValue()),
            PropertyType.PropertyType_Length => IfcValue.FromReal(p.GetLengthValue(LengthUnit.LengthUnit_Meters)),
            PropertyType.PropertyType_Area => IfcValue.FromReal(p.GetAreaValue(AreaUnit.AreaUnit_Meters2)),
            PropertyType.PropertyType_Volume => IfcValue.FromReal(p.GetVolumeValue(VolumeUnit.VolumeUnit_Meters3)),
            PropertyType.PropertyType_Mass => IfcValue.FromReal(p.GetMassValue(MassUnit.MassUnit_Kilograms)),
            PropertyType.PropertyType_Angle => IfcValue.FromReal(p.GetAngleValue(AngleUnit.AngleUnit_Radians)),
            _ => null,
        };
        return v is null
            ? new RengaValue(RengaValueOrigin.Property, source, typeName, false, null, "тип свойства не определён")
            : new RengaValue(RengaValueOrigin.Property, source, typeName, true, v);
    }

    public static RengaValue ReadQuantity(IQuantity q)
    {
        var t = q.Type;
        var typeName = t.ToString().Replace("QuantityType_", string.Empty, StringComparison.Ordinal);
        var source = $"количество «{q.Name}»";
        if (!q.HasValue())
        {
            return new RengaValue(RengaValueOrigin.Quantity, source, typeName, false, null);
        }

        IfcValue? v = t switch
        {
            QuantityType.QuantityType_Count => IfcValue.FromInteger(q.AsCount()),
            QuantityType.QuantityType_Length => IfcValue.FromReal(q.AsLength(LengthUnit.LengthUnit_Meters)),
            QuantityType.QuantityType_Elevation => IfcValue.FromReal(q.AsElevation(LengthUnit.LengthUnit_Meters)),
            QuantityType.QuantityType_Area => IfcValue.FromReal(q.AsArea(AreaUnit.AreaUnit_Meters2)),
            QuantityType.QuantityType_Volume => IfcValue.FromReal(q.AsVolume(VolumeUnit.VolumeUnit_Meters3)),
            QuantityType.QuantityType_Mass => IfcValue.FromReal(q.AsMass(MassUnit.MassUnit_Kilograms)),
            QuantityType.QuantityType_Angle => IfcValue.FromReal(q.AsAngle(AngleUnit.AngleUnit_Radians)),
            _ => null,
        };
        return v is null
            ? new RengaValue(RengaValueOrigin.Quantity, source, typeName, false, null, "тип количества не определён")
            : new RengaValue(RengaValueOrigin.Quantity, source, typeName, true, v);
    }

    /// <summary>Имена типов объектов из констант утилиты SDK (Renga.EntityTypes.*).</summary>
    private static Dictionary<Guid, string> LoadTypeNames()
    {
        var map = new Dictionary<Guid, string>();
        var t = typeof(ActionEventSource).Assembly.GetType("Renga.EntityTypes");
        if (t is null)
        {
            return map;
        }

        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Static))
        {
            if (p.PropertyType == typeof(Guid) && p.GetValue(null) is Guid g)
            {
                map.TryAdd(g, p.Name);
            }
        }

        return map;
    }
}
