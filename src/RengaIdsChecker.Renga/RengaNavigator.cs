using Renga;

namespace RengaIdsChecker.Renga;

/// <summary>
/// Навигация к объектам в Renga: выделение, показ, изоляция, подсветка (члены API ≤ 2.46).
/// Произвольного цвета подсветки в API нет — используются режимы VisualStyle.
/// </summary>
public sealed class RengaNavigator
{
    private readonly IApplication app;
    private int[]? hiddenBeforeIsolate;
    private int isolatedViewId = -1;

    public RengaNavigator(IApplication app) => this.app = app;

    /// <summary>Выделить объекты и показать их в активном 3D-виде (ShowObjects работает только в 3D).</summary>
    public string Show(IReadOnlyCollection<int> ids)
    {
        var valid = ExistingIds(ids);
        if (valid.Length == 0)
        {
            return "Объекты не найдены в модели (удалены, или это здание, участок либо проект).";
        }

        app.Selection.SetSelectedObjects(valid);
        if (app.ActiveView is IModelView view && view.Type == ViewType.ViewType_View3D)
        {
            view.ShowObjects(valid);
            return $"Выделено и показано объектов: {valid.Length}.";
        }

        return $"Выделено объектов: {valid.Length}. Приближение работает только в 3D-виде.";
    }

    public string Select(IReadOnlyCollection<int> ids)
    {
        var valid = ExistingIds(ids);
        app.Selection.SetSelectedObjects(valid);
        return $"Выделено объектов: {valid.Length}.";
    }

    /// <summary>Скрыть в активном виде всё, кроме указанных объектов. Повторный вызов сначала восстанавливает вид.</summary>
    public string Isolate(IReadOnlyCollection<int> ids)
    {
        if (app.ActiveView is not IModelView view)
        {
            return "Активный вид не является видом модели.";
        }

        Restore();
        var keep = new HashSet<int>(ExistingIds(ids));
        if (keep.Count == 0)
        {
            return "Нет объектов для изоляции.";
        }

        hiddenBeforeIsolate = view.GetHiddenObjects() ?? Array.Empty<int>();
        isolatedViewId = view.Id;
        var toHide = (view.GetVisibleObjects() ?? Array.Empty<int>()).Where(id => !keep.Contains(id)).ToArray();
        if (toHide.Length > 0)
        {
            view.SetObjectsVisibility(toHide, false);
        }

        view.SetObjectsVisibility(keep.ToArray(), true);
        app.Selection.SetSelectedObjects(keep.ToArray());
        if (view.Type == ViewType.ViewType_View3D)
        {
            view.ShowObjects(keep.ToArray());
        }

        return $"Изолировано объектов: {keep.Count}; скрыто: {toHide.Length}.";
    }

    /// <summary>Вернуть видимость, бывшую до изоляции (в том же виде).</summary>
    public string Restore()
    {
        if (hiddenBeforeIsolate is null || app.ActiveView is not IModelView view || view.Id != isolatedViewId)
        {
            hiddenBeforeIsolate = null;
            return "Нечего восстанавливать.";
        }

        var all = app.Project.Model.GetObjects().GetIds() ?? Array.Empty<int>();
        var wasHidden = new HashSet<int>(hiddenBeforeIsolate);
        var show = all.Where(id => !wasHidden.Contains(id)).ToArray();
        if (show.Length > 0)
        {
            view.SetObjectsVisibility(show, true);
        }

        hiddenBeforeIsolate = null;
        return "Видимость восстановлена.";
    }

    /// <summary>Подсветка: нарушители — цветной режим, остальные видимые — каркас.</summary>
    public string Highlight(IReadOnlyCollection<int> ids)
    {
        if (app.ActiveView is not IModelView view)
        {
            return "Активный вид не является видом модели.";
        }

        var keep = new HashSet<int>(ExistingIds(ids));
        var others = (view.GetVisibleObjects() ?? Array.Empty<int>()).Where(id => !keep.Contains(id)).ToArray();
        if (others.Length > 0)
        {
            view.SetObjectsVisualStyle(others, VisualStyle.VisualStyle_Wireframe);
        }

        if (keep.Count > 0)
        {
            view.SetObjectsVisualStyle(keep.ToArray(), VisualStyle.VisualStyle_Color);
        }

        return $"Подсвечено объектов: {keep.Count}.";
    }

    public string ResetHighlight()
    {
        if (app.ActiveView is not IModelView view)
        {
            return "Активный вид не является видом модели.";
        }

        var visible = view.GetVisibleObjects() ?? Array.Empty<int>();
        if (visible.Length > 0)
        {
            // Возврат к стилю вида (поведение VisualStyle_Undefined для объектов не документировано).
            view.SetObjectsVisualStyle(visible, view.VisualStyle);
        }

        return "Режим отображения сброшен.";
    }

    private int[] ExistingIds(IReadOnlyCollection<int> ids)
    {
        if (!app.HasProject())
        {
            return Array.Empty<int>();
        }

        var objects = app.Project.Model.GetObjects();
        return ids.Where(id => id > 0 && objects.GetById(id) is not null).Distinct().ToArray();
    }
}
