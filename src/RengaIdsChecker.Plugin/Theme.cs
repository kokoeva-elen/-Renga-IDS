using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ellipse = System.Windows.Shapes.Ellipse;
using Shape = System.Windows.Shapes.Shape;
using VectorPath = System.Windows.Shapes.Path;

namespace RengaIdsChecker.Plugin;

/// <summary>Статус в терминах интерфейса (плитки, цвета чернил).</summary>
internal enum UiStatus
{
    Remarks,
    Warnings,
    Ok,
    NotChecked,
}

/// <summary>
/// Визуальный язык окна в цветах Renga: светлый сине-серый фон, коралловые действия, чернила штампа для статусов.
/// Шрифты: Bahnschrift (DIN, инженерный) для цифр и заголовков, Segoe UI для текста. Оба входят в Windows 10/11.
/// Шаблоны собираются в коде: проект собирается без XAML-компилятора.
/// </summary>
internal static class Theme
{
    // Фирменные цвета Renga (иконка Renga.exe): коралл #FA6060 и сине-серый #6E7B8A.
    public static readonly SolidColorBrush Paper = Hex("#F4F5F7");
    public static readonly SolidColorBrush Sheet = Hex("#FFFFFF");
    public static readonly SolidColorBrush Graphite = Hex("#2B323B");
    public static readonly SolidColorBrush Ink2 = Hex("#636F7E");
    public static readonly SolidColorBrush Slate = Hex("#6E7B8A");
    public static readonly SolidColorBrush Line = Hex("#DDE1E6");
    public static readonly SolidColorBrush Hover = Hex("#ECEFF2");
    public static readonly SolidColorBrush Pressed = Hex("#E1E5EA");
    public static readonly SolidColorBrush Selected = Hex("#E4E8ED");

    // Коралл: только действия и акценты. Для белого текста на кнопке тон глубже фирменного, чтобы текст читался.
    public static readonly SolidColorBrush Coral = Hex("#FA6060");
    public static readonly SolidColorBrush Accent = Hex("#E8504F");
    public static readonly SolidColorBrush AccentHover = Hex("#D94342");
    public static readonly SolidColorBrush AccentPressed = Hex("#C23838");
    public static readonly SolidColorBrush AccentLight = Hex("#FDEBEA");
    public static readonly SolidColorBrush Track = Hex("#C5CCD4");

    // Чернила статусов. Замечания темнее коралла, чтобы не путаться с кнопками.
    public static readonly SolidColorBrush Fail = Hex("#A82430");
    public static readonly SolidColorBrush Warn = Hex("#B9771A");
    public static readonly SolidColorBrush Ok = Hex("#2F7A4E");
    public static readonly SolidColorBrush Muted = Hex("#8692A0");

    public static readonly FontFamily Display = new("Bahnschrift, Segoe UI");
    public static readonly FontFamily Body = new("Segoe UI");

    public static SolidColorBrush Ink(UiStatus s) => s switch
    {
        UiStatus.Remarks => Fail,
        UiStatus.Warnings => Warn,
        UiStatus.Ok => Ok,
        _ => Muted,
    };

    /// <summary>Тот же цвет с прозрачностью: фон выбранной плитки, подложки.</summary>
    public static SolidColorBrush Tint(SolidColorBrush b, byte alpha)
    {
        var c = b.Color;
        var t = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        t.Freeze();
        return t;
    }

    private static SolidColorBrush Hex(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    // ---------------- Иконки (линейные, сетка 16×16) ----------------

    private static readonly Dictionary<string, string> IconData = new()
    {
        ["ids"] = "M4 1.5 H9.5 L13 5 V14.5 H4 Z M9.5 1.5 V5 H13 M6.3 9.4 L7.8 10.9 L10.8 7.9",
        ["props"] = "M2 3.5 H14 V12.5 H2 Z M2 7 H14 M6.5 3.5 V12.5",
        ["classes"] = "M8 1.8 L13.5 4.8 V11.2 L8 14.2 L2.5 11.2 V4.8 Z M2.5 4.8 L8 7.8 L13.5 4.8 M8 7.8 V14.2",
        ["show"] = "M8 1.8 V4.3 M8 11.7 V14.2 M1.8 8 H4.3 M11.7 8 H14.2 M5 8 A3 3 0 1 0 11 8 A3 3 0 1 0 5 8 Z",
        ["isolate"] = "M2 5.5 V2 H5.5 M10.5 2 H14 V5.5 M14 10.5 V14 H10.5 M5.5 14 H2 V10.5 M6 6 H10 V10 H6 Z",
        ["highlight"] = "M10 2.5 L13.5 6 L7 12.5 H3.5 V9 Z M8.5 4 L12 7.5 M2 14.5 H14",
        ["reset"] = "M3.2 8 A4.8 4.8 0 1 0 4.6 4.6 M3 2.2 V5.2 H6",
        ["export"] = "M8 2 V10 M4.5 6.5 L8 10 L11.5 6.5 M2.5 11 V13.5 H13.5 V11",
        ["chevron"] = "M4.5 6.5 L8 10 L11.5 6.5",
        ["play"] = "M5 3.2 V12.8 L12.6 8 Z",
    };

    public static VectorPath Icon(string name, Brush stroke, double size = 16, double thickness = 1.5)
    {
        var p = new VectorPath
        {
            Data = Geometry.Parse(IconData[name]),
            Stroke = stroke,
            StrokeThickness = thickness,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 16,
            Height = 16,
            Stretch = Stretch.None,
            SnapsToDevicePixels = false,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (Math.Abs(size - 16) > 0.1)
        {
            p.LayoutTransform = new ScaleTransform(size / 16, size / 16);
        }

        return p;
    }

    // ---------------- Шаблоны и стили ----------------

    /// <summary>Плоская кнопка: рамка + содержимое, цвета задаёт стиль.</summary>
    private static ControlTemplate FlatTemplate(CornerRadius radius)
    {
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.CornerRadiusProperty, radius);
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        bd.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        bd.AppendChild(cp);
        return new ControlTemplate(typeof(ButtonBase)) { VisualTree = bd };
    }

    public static Style FlatStyle(
        Type target,
        Brush background,
        Brush hover,
        Brush pressed,
        Brush foreground,
        CornerRadius radius,
        Brush? border = null,
        Brush? checkedBackground = null,
        Brush? checkedBorder = null,
        HorizontalAlignment content = HorizontalAlignment.Center)
    {
        var s = new Style(target);
        s.Setters.Add(new Setter(Control.TemplateProperty, FlatTemplate(radius)));
        s.Setters.Add(new Setter(Control.BackgroundProperty, background));
        s.Setters.Add(new Setter(Control.ForegroundProperty, foreground));
        s.Setters.Add(new Setter(Control.BorderBrushProperty, border ?? Brushes.Transparent));
        s.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(border is null ? 0 : 1)));
        s.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, content));
        s.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        s.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        s.Setters.Add(new Setter(Control.FontFamilyProperty, Body));

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, hover));
        s.Triggers.Add(hoverTrigger);

        var pressedTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressedTrigger.Setters.Add(new Setter(Control.BackgroundProperty, pressed));
        s.Triggers.Add(pressedTrigger);

        if (checkedBackground is not null)
        {
            var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrigger.Setters.Add(new Setter(Control.BackgroundProperty, checkedBackground));
            if (checkedBorder is not null)
            {
                checkedTrigger.Setters.Add(new Setter(Control.BorderBrushProperty, checkedBorder));
            }

            s.Triggers.Add(checkedTrigger);
        }

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
        disabled.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Arrow));
        s.Triggers.Add(disabled);
        return s;
    }

    /// <summary>Переключатель: подпись слева, «ползунок» справа; вся строка кликабельна.</summary>
    public static Style SwitchStyle()
    {
        var root = new FrameworkElementFactory(typeof(DockPanel));
        root.SetValue(Panel.BackgroundProperty, Brushes.Transparent);

        var track = new FrameworkElementFactory(typeof(Border), "track");
        track.SetValue(DockPanel.DockProperty, Dock.Right);
        track.SetValue(FrameworkElement.WidthProperty, 32.0);
        track.SetValue(FrameworkElement.HeightProperty, 18.0);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        track.SetValue(Border.BackgroundProperty, Track);
        track.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 0, 0));
        track.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);

        var thumb = new FrameworkElementFactory(typeof(Ellipse), "thumb");
        thumb.SetValue(FrameworkElement.WidthProperty, 14.0);
        thumb.SetValue(FrameworkElement.HeightProperty, 14.0);
        thumb.SetValue(Shape.FillProperty, Sheet);
        thumb.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0));
        thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        thumb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        track.AppendChild(thumb);
        root.AppendChild(track);

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        root.AppendChild(cp);

        var template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = root };
        var on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        on.Setters.Add(new Setter(Border.BackgroundProperty, Accent, "track"));
        on.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "thumb"));
        template.Triggers.Add(on);
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88, "track"));
        template.Triggers.Add(hover);

        var s = new Style(typeof(ToggleButton));
        s.Setters.Add(new Setter(Control.TemplateProperty, template));
        s.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        s.Setters.Add(new Setter(Control.ForegroundProperty, Graphite));
        return s;
    }

    /// <summary>Строки списков: без системной синей подсветки; наведение и выбор в сине-серых тонах.</summary>
    public static Style ListItemStyle(Thickness padding)
    {
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        bd.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        bd.AppendChild(cp);

        var s = new Style(typeof(ListBoxItem));
        s.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = bd }));
        s.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        s.Setters.Add(new Setter(Control.BorderBrushProperty, Line));
        s.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        s.Setters.Add(new Setter(Control.PaddingProperty, padding));
        s.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        s.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, Hover));
        s.Triggers.Add(hover);
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, Selected));
        s.Triggers.Add(selected);
        return s;
    }

    // ---------------- Мелкие фабрики ----------------

    public static TextBlock Text(string text, double size = 13, Brush? color = null, FontWeight? weight = null, FontFamily? family = null, TextWrapping wrap = TextWrapping.Wrap) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color ?? Graphite,
        FontWeight = weight ?? FontWeights.Normal,
        FontFamily = family ?? Body,
        TextWrapping = wrap,
        TextTrimming = wrap == TextWrapping.NoWrap ? TextTrimming.CharacterEllipsis : TextTrimming.None,
    };

    public static StackPanel IconLabel(string icon, string text, Brush color, double gap = 7)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(Icon(icon, color));
        var t = Text(text, 13, color, wrap: TextWrapping.NoWrap);
        t.Margin = new Thickness(gap, 0, 0, 0);
        t.VerticalAlignment = VerticalAlignment.Center;
        sp.Children.Add(t);
        return sp;
    }

    public static string Plural(int n, string one, string few, string many)
    {
        var n100 = Math.Abs(n) % 100;
        var n10 = n100 % 10;
        if (n100 is >= 11 and <= 14)
        {
            return many;
        }

        return n10 == 1 ? one : n10 is >= 2 and <= 4 ? few : many;
    }
}
