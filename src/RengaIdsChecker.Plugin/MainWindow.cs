using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using Rectangle = System.Windows.Shapes.Rectangle;
using Microsoft.Win32;
using Renga;
using RengaIdsChecker.Core.Engine;
using RengaIdsChecker.Core.Ids;
using RengaIdsChecker.Core.Mapping;
using RengaIdsChecker.Core.Reports;
using RengaIdsChecker.Renga;

namespace RengaIdsChecker.Plugin;

/// <summary>
/// Окно IDS Checker. Компоновка «пульт нормоконтроля»: слева исходные данные и запуск,
/// справа штамп с итогом, плитки-фильтры, требования и элементы выбранного требования.
/// WPF собирается в коде (без XAML).
/// </summary>
public sealed class MainWindow : Window
{
    private const int MaxGroupsShown = 400;

    private readonly IApplication app;
    private readonly Settings settings;
    private readonly RengaNavigator navigator;
    private readonly string pluginFolder;

    // Исходные данные
    private SourceRow idsRow = null!;
    private SourceRow attrRow = null!;
    private SourceRow typeRow = null!;
    private readonly ToggleButton[] scopeButtons = new ToggleButton[3];
    private readonly TextBlock scopeHint = Theme.Text(string.Empty, 12, Theme.Ink2);
    private readonly ToggleButton strictSwitch = new();
    private readonly ToggleButton caseSwitch = new();
    private readonly Button runButton = new();

    // Итог
    private readonly Border stampOuter = new();
    private readonly Border stampInner = new();
    private readonly TextBlock stampTop = Theme.Text("Нормоконтроль IDS", 11.5, wrap: TextWrapping.NoWrap);
    private readonly TextBlock stampVerdict = Theme.Text(string.Empty, 21, family: Theme.Display, weight: FontWeights.SemiBold);
    private readonly TextBlock stampDate = Theme.Text(string.Empty, 12.5, family: Theme.Display, wrap: TextWrapping.NoWrap);
    private readonly TextBlock headline = Theme.Text(string.Empty, 21, family: Theme.Display);
    private readonly TextBlock subline = Theme.Text(string.Empty, 13, Theme.Ink2);
    private readonly Grid proportion = new() { Height = 4, Margin = new Thickness(0, 12, 0, 0) };
    private readonly UniformGrid tiles = new() { Columns = 4, Rows = 1, Margin = new Thickness(0, 14, 0, 0) };
    private readonly Dictionary<UiStatus, (ToggleButton Button, TextBlock Value)> tileMap = new();

    // Списки
    private readonly Grid workArea = new();
    private readonly UIElement emptyState;
    private readonly ListBox specList = new();
    private readonly ListBox groupList = new();
    private readonly TextBlock groupTitle = Theme.Text("Элементы", 16, family: Theme.Display, wrap: TextWrapping.NoWrap);
    private readonly TextBlock groupSubtitle = Theme.Text(string.Empty, 12, Theme.Ink2, wrap: TextWrapping.NoWrap);
    private readonly ToggleButton autoShow = new();
    private readonly TextBox details = new();
    private readonly List<Button> navButtons = new();

    // Подвал
    private readonly TextBlock statusText = Theme.Text(string.Empty, 12.5, Theme.Ink2, wrap: TextWrapping.NoWrap);
    private readonly Button reportButton = new();
    private readonly TextBlock projectName = Theme.Text(string.Empty, 12.5, Theme.Ink2, wrap: TextWrapping.NoWrap);

    private CheckRun? run;
    private UiStatus? statusFilter;
    private int specFilter = -1;
    private bool suppressSelection;

    public MainWindow(IApplication app, string pluginFolder)
    {
        this.app = app;
        this.pluginFolder = pluginFolder;
        navigator = new RengaNavigator(app);
        settings = Settings.Load();

        Title = "IDS Checker";
        Width = 1240;
        Height = 790;
        MinWidth = 980;
        MinHeight = 620;
        Background = Theme.Paper;
        FontFamily = Theme.Body;
        FontSize = 13;
        Foreground = Theme.Graphite;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        emptyState = BuildEmptyState();
        Content = BuildLayout();
        LoadSettings();
        ShowEmpty();
        Closed += (_, _) => SaveSettings();
    }

    // =====================================================================
    // Разметка
    // =====================================================================

    private UIElement BuildLayout()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader();
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(304) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sidebar = BuildSidebar();
        Grid.SetColumn(sidebar, 0);
        body.Children.Add(sidebar);
        var main = BuildMain();
        Grid.SetColumn(main, 1);
        body.Children.Add(main);
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var footer = BuildFooter();
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        return root;
    }

    private UIElement BuildHeader()
    {
        var dock = new DockPanel { LastChildFill = true };
        projectName.VerticalAlignment = VerticalAlignment.Center;
        projectName.MaxWidth = 460;
        DockPanel.SetDock(projectName, Dock.Right);
        dock.Children.Add(projectName);

        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        var logoPath = Path.Combine(pluginFolder, "ids_checker_24.png");
        if (File.Exists(logoPath))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(logoPath);
                bmp.EndInit();
                brand.Children.Add(new Image { Source = bmp, Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
            {
                Log.Write("Logo: " + ex.Message);
            }
        }

        var title = Theme.Text("IDS Checker", 19, family: Theme.Display, wrap: TextWrapping.NoWrap);
        title.VerticalAlignment = VerticalAlignment.Center;
        brand.Children.Add(title);
        var tagline = Theme.Text("Проверка модели по требованиям IDS до выгрузки в IFC", 12.5, Theme.Ink2, wrap: TextWrapping.NoWrap);
        tagline.VerticalAlignment = VerticalAlignment.Center;
        tagline.Margin = new Thickness(14, 2, 0, 0);
        brand.Children.Add(tagline);
        dock.Children.Add(brand);

        return new Border
        {
            Background = Theme.Sheet,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(20, 12, 20, 12),
            Child = dock,
        };
    }

    private UIElement BuildSidebar()
    {
        var stack = new StackPanel { Margin = new Thickness(14, 16, 14, 8) };

        stack.Children.Add(SectionLabel("Требования"));
        idsRow = new SourceRow("ids", "Файл IDS", "IDS (*.ids;*.xml)|*.ids;*.xml|Все файлы|*.*");
        idsRow.Picked += p => { settings.IdsPath = p; ShowIdsInfo(); SaveSettings(); };
        stack.Children.Add(idsRow.Button);

        stack.Children.Add(SectionLabel("Сопоставление для IFC"));
        attrRow = new SourceRow("props", "Свойства и наборы", "Сопоставление Renga (*.json)|*.json|Все файлы|*.*");
        attrRow.Picked += p => { settings.AttributeMappingPath = p; ShowMappingInfo(); SaveSettings(); };
        stack.Children.Add(attrRow.Button);
        typeRow = new SourceRow("classes", "Классы IFC", "Сопоставление Renga (*.json)|*.json|Все файлы|*.*");
        typeRow.Picked += p => { settings.TypeMappingPath = p; ShowMappingInfo(); SaveSettings(); };
        stack.Children.Add(typeRow.Button);
        var mapHint = Theme.Text("Те же файлы, по которым модель выгружается в IFC. По умолчанию берутся из папки IFCMap установленной Renga.", 12, Theme.Ink2);
        mapHint.Margin = new Thickness(10, 4, 4, 0);
        stack.Children.Add(mapHint);

        stack.Children.Add(SectionLabel("Что проверить"));
        stack.Children.Add(BuildScopeSelector());
        scopeHint.Margin = new Thickness(2, 6, 2, 0);
        stack.Children.Add(scopeHint);

        stack.Children.Add(SectionLabel("Параметры"));
        ConfigureSwitch(strictSwitch, "Несовпадение типа данных считать замечанием");
        stack.Children.Add(strictSwitch);
        ConfigureSwitch(caseSwitch, "Сравнивать без учёта регистра");
        caseSwitch.Margin = new Thickness(0, 10, 0, 0);
        stack.Children.Add(caseSwitch);
        var caseHint = Theme.Text("Отступление от IDS 1.0, только для поиска причин.", 12, Theme.Ink2);
        caseHint.Margin = new Thickness(2, 4, 44, 0);
        stack.Children.Add(caseHint);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack };

        // Запуск — всегда внизу колонки.
        runButton.Style = Theme.FlatStyle(typeof(Button), Theme.Accent, Theme.AccentHover, Theme.AccentPressed, Brushes.White, new CornerRadius(6));
        runButton.Height = 44;
        runButton.Content = Theme.IconLabel("play", "Проверить модель", Brushes.White, 9);
        if (((StackPanel)runButton.Content).Children[1] is TextBlock runText)
        {
            runText.FontFamily = Theme.Display;
            runText.FontSize = 15.5;
        }

        runButton.Click += (_, _) => RunCheck();
        var runNote = Theme.Text("Модель не изменяется: плагин только читает данные и выделяет элементы.", 11.5, Theme.Ink2);
        runNote.Margin = new Thickness(2, 8, 2, 0);
        var runBlock = new StackPanel { Margin = new Thickness(14, 10, 14, 16) };
        runBlock.Children.Add(runButton);
        runBlock.Children.Add(runNote);

        var dock = new DockPanel();
        DockPanel.SetDock(runBlock, Dock.Bottom);
        dock.Children.Add(runBlock);
        dock.Children.Add(scroll);

        return new Border
        {
            Background = Theme.Paper,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = dock,
        };
    }

    private UIElement BuildScopeSelector()
    {
        var grid = new UniformGrid { Columns = 3, Rows = 1, Margin = new Thickness(2) };
        var labels = new[] { "Вся модель", "Видимые", "Выделенные" };
        var style = Theme.FlatStyle(typeof(ToggleButton), Brushes.Transparent, Theme.Hover, Theme.Pressed, Theme.Graphite, new CornerRadius(5),
            checkedBackground: Theme.AccentLight);
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            var b = new ToggleButton
            {
                Style = style,
                Content = labels[i],
                Padding = new Thickness(4, 7, 4, 7),
                Margin = new Thickness(1),
                FontSize = 12.5,
            };
            b.Click += (_, _) => SelectScope(index);
            scopeButtons[i] = b;
            grid.Children.Add(b);
        }

        return new Border
        {
            Background = Theme.Sheet,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Child = grid,
        };
    }

    private void SelectScope(int index)
    {
        for (var i = 0; i < 3; i++)
        {
            scopeButtons[i].IsChecked = i == index;
            scopeButtons[i].Foreground = i == index ? Theme.Accent : Theme.Graphite;
            scopeButtons[i].FontWeight = i == index ? FontWeights.SemiBold : FontWeights.Normal;
        }

        settings.Scope = index;
        scopeHint.Text = index switch
        {
            1 => "Элементы, видимые на активном виде.",
            2 => "Элементы, выделенные в Renga сейчас.",
            _ => "Все элементы модели, а также здание, участок и проект.",
        };
    }

    private static void ConfigureSwitch(ToggleButton toggle, string label)
    {
        toggle.Style = Theme.SwitchStyle();
        toggle.Content = Theme.Text(label, 13);
        toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
        toggle.Margin = new Thickness(2, 0, 0, 0);
    }

    private static TextBlock SectionLabel(string text)
    {
        var t = Theme.Text(text, 12, Theme.Ink2, FontWeights.SemiBold, wrap: TextWrapping.NoWrap);
        t.Margin = new Thickness(2, 18, 0, 6);
        return t;
    }

    private UIElement BuildMain()
    {
        var grid = new Grid { Background = Theme.Sheet };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Итог: штамп + сводка + плитки.
        var summary = new Grid { Margin = new Thickness(26, 20, 26, 18) };
        summary.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        summary.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var stamp = BuildStamp();
        Grid.SetColumn(stamp, 0);
        summary.Children.Add(stamp);

        var info = new StackPanel { Margin = new Thickness(26, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(headline);
        subline.Margin = new Thickness(0, 6, 0, 0);
        info.Children.Add(subline);
        info.Children.Add(proportion);
        BuildTiles();
        info.Children.Add(tiles);
        Grid.SetColumn(info, 1);
        summary.Children.Add(info);
        Grid.SetRow(summary, 0);
        grid.Children.Add(summary);

        // Рабочая зона: требования | элементы.
        workArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 260 });
        workArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star), MinWidth = 380 });
        var specs = BuildSpecPane();
        Grid.SetColumn(specs, 0);
        workArea.Children.Add(specs);
        var groups = BuildGroupPane();
        Grid.SetColumn(groups, 1);
        workArea.Children.Add(groups);

        var workBorder = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = workArea };
        var host = new Grid();
        host.Children.Add(workBorder);
        host.Children.Add(emptyState);
        Grid.SetRow(host, 1);
        grid.Children.Add(host);
        return grid;
    }

    private UIElement BuildStamp()
    {
        stampTop.TextAlignment = TextAlignment.Center;
        stampVerdict.TextAlignment = TextAlignment.Center;
        stampVerdict.LineHeight = 23;
        stampVerdict.Margin = new Thickness(0, 6, 0, 6);
        stampDate.TextAlignment = TextAlignment.Center;

        var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(stampTop);
        content.Children.Add(new Rectangle { Height = 1, Margin = new Thickness(6, 5, 6, 0), Fill = Theme.Line, Name = "stampRule" });
        content.Children.Add(stampVerdict);
        content.Children.Add(stampDate);

        stampInner.BorderThickness = new Thickness(1);
        stampInner.CornerRadius = new CornerRadius(3);
        stampInner.Padding = new Thickness(10, 9, 10, 10);
        stampInner.Child = content;

        stampOuter.BorderThickness = new Thickness(2.5);
        stampOuter.CornerRadius = new CornerRadius(6);
        stampOuter.Padding = new Thickness(3);
        stampOuter.Width = 178;
        stampOuter.MinHeight = 118;
        stampOuter.Margin = new Thickness(4, 2, 0, 2);
        stampOuter.Child = stampInner;
        stampOuter.RenderTransformOrigin = new Point(0.5, 0.5);
        stampOuter.RenderTransform = new RotateTransform(-3);
        stampOuter.VerticalAlignment = VerticalAlignment.Center;
        return stampOuter;
    }

    /// <summary>Штамп нормоконтроля: заголовок, вердикт, дата. Цвет «чернил» по итогу.</summary>
    private void SetStamp(SolidColorBrush ink, string verdict, string date)
    {
        stampOuter.BorderBrush = ink;
        stampInner.BorderBrush = ink;
        stampOuter.Background = Theme.Tint(ink, 0x0D);
        stampTop.Foreground = ink;
        stampVerdict.Text = verdict;
        stampVerdict.Foreground = ink;
        stampDate.Text = date;
        stampDate.Foreground = ink;
        stampDate.Visibility = string.IsNullOrEmpty(date) ? Visibility.Collapsed : Visibility.Visible;
        if (stampTop.Parent is StackPanel sp && sp.Children[1] is Rectangle rule)
        {
            rule.Fill = Theme.Tint(ink, 0x80);
        }
    }

    private void BuildTiles()
    {
        foreach (var (status, label) in new[]
                 {
                     (UiStatus.Remarks, "замечания"),
                     (UiStatus.Warnings, "предупреждения"),
                     (UiStatus.Ok, "выполнено"),
                     (UiStatus.NotChecked, "не проверено"),
                 })
        {
            var ink = Theme.Ink(status);
            var value = Theme.Text("0", 24, ink, family: Theme.Display, wrap: TextWrapping.NoWrap);
            var caption = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            caption.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0) });
            caption.Children.Add(Theme.Text(label, 12, Theme.Ink2, wrap: TextWrapping.NoWrap));
            var content = new StackPanel();
            content.Children.Add(value);
            content.Children.Add(caption);

            var b = new ToggleButton
            {
                Style = Theme.FlatStyle(typeof(ToggleButton), Theme.Sheet, Theme.Hover, Theme.Pressed, Theme.Graphite, new CornerRadius(7),
                    border: Theme.Line, checkedBackground: Theme.Tint(ink, 0x1A), checkedBorder: ink, content: HorizontalAlignment.Left),
                Content = content,
                Padding = new Thickness(14, 8, 12, 9),
                Margin = new Thickness(0, 0, 10, 0),
                ToolTip = "Показать только эти результаты. Повторное нажатие снимает фильтр.",
            };
            b.Click += (_, _) =>
            {
                statusFilter = statusFilter == status ? null : status;
                SyncTiles();
                RefreshGroups();
            };
            tileMap[status] = (b, value);
            tiles.Children.Add(b);
        }
    }

    private UIElement BuildSpecPane()
    {
        var head = new StackPanel { Margin = new Thickness(26, 14, 16, 10) };
        head.Children.Add(Theme.Text("Требования", 16, family: Theme.Display, wrap: TextWrapping.NoWrap));
        head.Children.Add(Theme.Text("Спецификации файла IDS", 12, Theme.Ink2, wrap: TextWrapping.NoWrap));

        specList.BorderThickness = new Thickness(0);
        specList.Background = Brushes.Transparent;
        specList.ItemContainerStyle = Theme.ListItemStyle(new Thickness(0));
        specList.Margin = new Thickness(14, 0, 0, 0);
        ScrollViewer.SetHorizontalScrollBarVisibility(specList, ScrollBarVisibility.Disabled);
        specList.SelectionChanged += (_, _) =>
        {
            if (suppressSelection)
            {
                return;
            }

            specFilter = specList.SelectedItem is FrameworkElement { Tag: int idx } ? idx : -1;
            RefreshGroups();
        };

        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(specList);
        return new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = dock };
    }

    private UIElement BuildGroupPane()
    {
        var titleText = new StackPanel();
        titleText.Children.Add(groupTitle);
        titleText.Children.Add(groupSubtitle);
        var titleBlock = new DockPanel { Margin = new Thickness(22, 14, 22, 0) };
        DockPanel.SetDock(autoShow, Dock.Right);
        titleBlock.Children.Add(autoShow);
        titleBlock.Children.Add(titleText);

        var toolbar = new WrapPanel { Margin = new Thickness(16, 8, 16, 8) };
        var ghost = Theme.FlatStyle(typeof(Button), Brushes.Transparent, Theme.Hover, Theme.Pressed, Theme.Graphite, new CornerRadius(5));
        foreach (var (icon, text, tip, action) in new (string, string, string, Func<RengaNavigator, string>)[]
                 {
                     ("show", "Показать", "Выделить элементы и приблизить их на 3D-виде", n => n.Show(SelectedIds())),
                     ("isolate", "Изолировать", "Скрыть на активном виде всё, кроме выбранных элементов", n => n.Isolate(SelectedIds())),
                     ("highlight", "Подсветить", "Элементы с замечаниями цветом, остальные каркасом", n => n.Highlight(FailureIds())),
                     ("reset", "Сбросить вид", "Вернуть видимость и отображение элементов", n => n.Restore() + " " + n.ResetHighlight()),
                 })
        {
            var b = new Button { Style = ghost, Content = Theme.IconLabel(icon, text, Theme.Graphite), Padding = new Thickness(9, 6, 10, 6), Margin = new Thickness(0, 0, 4, 0), ToolTip = tip };
            b.Click += (_, _) => Navigate(action);
            navButtons.Add(b);
            toolbar.Children.Add(b);
        }

        ConfigureSwitch(autoShow, "Показывать при выборе");
        autoShow.HorizontalAlignment = HorizontalAlignment.Right;
        autoShow.VerticalAlignment = VerticalAlignment.Top;
        autoShow.Margin = new Thickness(12, 4, 0, 0);
        autoShow.ToolTip = "Сразу выделять и приближать элементы выбранной группы";
        autoShow.Checked += (_, _) => settings.AutoShow = true;
        autoShow.Unchecked += (_, _) => settings.AutoShow = false;

        groupList.BorderThickness = new Thickness(0);
        groupList.Background = Brushes.Transparent;
        groupList.SelectionMode = SelectionMode.Extended;
        groupList.ItemContainerStyle = Theme.ListItemStyle(new Thickness(0));
        ScrollViewer.SetHorizontalScrollBarVisibility(groupList, ScrollBarVisibility.Disabled);
        groupList.SelectionChanged += (_, _) => OnGroupSelected();
        groupList.MouseDoubleClick += (_, _) => Navigate(n => n.Show(SelectedIds()));

        details.IsReadOnly = true;
        details.BorderThickness = new Thickness(0);
        details.Background = Brushes.Transparent;
        details.TextWrapping = TextWrapping.Wrap;
        details.Foreground = Theme.Graphite;
        details.FontSize = 12.5;
        details.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        details.MaxHeight = 128;
        details.MinHeight = 44;
        var detailsBox = new Border
        {
            Background = Theme.Paper,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 10, 16, 10),
            Child = details,
        };

        var top = new StackPanel();
        top.Children.Add(titleBlock);
        top.Children.Add(toolbar);
        top.Children.Add(new Rectangle { Height = 1, Fill = Theme.Line });

        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        DockPanel.SetDock(detailsBox, Dock.Bottom);
        dock.Children.Add(detailsBox);
        dock.Children.Add(groupList);
        return dock;
    }

    private UIElement BuildEmptyState()
    {
        var panel = new StackPanel { MaxWidth = 560, Margin = new Thickness(40, 36, 40, 20), HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(Theme.Text("С чего начать", 16, family: Theme.Display));
        var steps = new[]
        {
            "Выберите файл требований IDS, например «Раздел ЦИМ: Архитектурные решения».",
            "Проверьте файлы сопоставления. Плагин смотрит на значения так, как они уйдут в IFC.",
            "Выберите область и нажмите «Проверить модель».",
        };
        for (var i = 0; i < steps.Length; i++)
        {
            var row = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var num = Theme.Text((i + 1).ToString(CultureInfo.InvariantCulture), 20, Theme.Accent, family: Theme.Display);
            num.Margin = new Thickness(0, -3, 0, 0);
            row.Children.Add(num);
            var t = Theme.Text(steps[i], 13.5);
            Grid.SetColumn(t, 1);
            row.Children.Add(t);
            panel.Children.Add(row);
        }

        var after = Theme.Text("После проверки здесь появятся требования IDS и элементы, которые их не проходят. Любую группу можно показать в модели или сохранить в отчёт.", 12.5, Theme.Ink2);
        after.Margin = new Thickness(34, 18, 0, 0);
        panel.Children.Add(after);
        return new Border { Background = Theme.Sheet, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = panel };
    }

    private UIElement BuildFooter()
    {
        reportButton.Style = Theme.FlatStyle(typeof(Button), Theme.Sheet, Theme.Hover, Theme.Pressed, Theme.Graphite, new CornerRadius(6), border: Theme.Line);
        var content = Theme.IconLabel("export", "Сохранить отчёт", Theme.Graphite);
        var chevron = Theme.Icon("chevron", Theme.Ink2, 14);
        chevron.Margin = new Thickness(8, 1, 0, 0);
        content.Children.Add(chevron);
        reportButton.Content = content;
        reportButton.Padding = new Thickness(12, 6, 10, 6);
        reportButton.IsEnabled = false;

        var menu = new ContextMenu { Placement = PlacementMode.Top, PlacementTarget = reportButton };
        foreach (var (text, kind) in new[] { ("HTML для просмотра и печати", "html"), ("Excel (XLSX)", "xlsx"), ("JSON для обработки", "json"), ("CSV", "csv") })
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => SaveReport(kind);
            menu.Items.Add(item);
        }

        reportButton.Click += (_, _) => menu.IsOpen = true;

        statusText.VerticalAlignment = VerticalAlignment.Center;
        var dock = new DockPanel();
        DockPanel.SetDock(reportButton, Dock.Right);
        dock.Children.Add(reportButton);
        dock.Children.Add(statusText);
        return new Border
        {
            Background = Theme.Paper,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 8, 16, 8),
            Child = dock,
        };
    }

    // =====================================================================
    // Состояния
    // =====================================================================

    private void ShowEmpty()
    {
        SetStamp(Theme.Muted, "Ожидает проверки", string.Empty);
        headline.Text = "Модель ещё не проверялась";
        subline.Text = "Итог появится здесь: сколько элементов не проходят требования и какие именно.";
        proportion.Visibility = Visibility.Collapsed;
        tiles.Visibility = Visibility.Collapsed;
        emptyState.Visibility = Visibility.Visible;
        workArea.Visibility = Visibility.Collapsed;
        reportButton.IsEnabled = false;
        UpdateProjectName();
        Status("Готово к проверке.");
    }

    private void ShowIdsInvalid(IdsLoadResult ids)
    {
        run = null;
        SetStamp(Theme.Muted, "IDS с ошибками", "модель не проверялась");
        headline.Text = "Файл IDS не прошёл проверку схемы";
        subline.Text = "Исправьте файл требований: ниже перечислены ошибки XML и XSD.";
        proportion.Visibility = Visibility.Collapsed;
        tiles.Visibility = Visibility.Collapsed;
        emptyState.Visibility = Visibility.Collapsed;
        workArea.Visibility = Visibility.Visible;
        suppressSelection = true;
        specList.Items.Clear();
        suppressSelection = false;
        groupList.Items.Clear();
        groupTitle.Text = "Ошибки файла IDS";
        groupSubtitle.Text = Path.GetFileName(settings.IdsPath);
        details.Text = string.Join(Environment.NewLine, ids.Diagnostics.Select(d => d.ToString()));
        reportButton.IsEnabled = false;
    }

    private void ShowResults(TimeSpan elapsed)
    {
        if (run is null)
        {
            return;
        }

        var counts = CountResults(run);
        var total = counts.Values.Sum();
        var clean = counts[UiStatus.Ok] + counts[UiStatus.Warnings];
        var date = DateTime.Now.ToString("dd.MM.yyyy  HH:mm", CultureInfo.InvariantCulture);
        switch (run.Overall)
        {
            case OverallStatus.Pass:
                SetStamp(Theme.Ok, "Соответствует", date);
                break;
            case OverallStatus.Fail:
                SetStamp(Theme.Fail, "Есть замечания", date);
                break;
            case OverallStatus.Incomplete:
                SetStamp(Theme.Warn, "Проверено частично", date);
                break;
            default:
                SetStamp(Theme.Muted, "Не проверено", date);
                break;
        }

        var withRemarks = run.Specifications
            .SelectMany(s => s.Objects.Where(o => o.Status == CheckStatus.Fail).Select(o => o.Object.Key))
            .Distinct().Count();
        headline.Text = withRemarks > 0
            ? $"{withRemarks} {Theme.Plural(withRemarks, "элемент", "элемента", "элементов")} с замечаниями"
            : run.Overall == OverallStatus.Incomplete ? "Замечаний нет, но проверено не всё" : "Замечаний нет";

        var objects = run.Model.Objects.Count;
        var specs = run.Specifications.Count;
        var idsName = run.Ids.Document?.Title ?? Path.GetFileNameWithoutExtension(settings.IdsPath);
        subline.Text = $"Прочитано {objects} {Theme.Plural(objects, "элемент", "элемента", "элементов")} модели, " +
                       $"{specs} {Theme.Plural(specs, "требование", "требования", "требований")} файла «{idsName}». " +
                       $"Проверка заняла {elapsed.TotalSeconds.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU"))} с." +
                       (total == 0 ? " Применимых элементов нет." : $" Без замечаний {clean} из {total} {Theme.Plural(total, "проверки", "проверок", "проверок")} элементов.");

        FillProportion(proportion, counts);
        proportion.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (status, (_, value)) in tileMap)
        {
            value.Text = counts[status].ToString("N0", CultureInfo.GetCultureInfo("ru-RU"));
        }

        statusFilter = counts[UiStatus.Remarks] > 0 ? UiStatus.Remarks : null;
        SyncTiles();
        tiles.Visibility = Visibility.Visible;
        emptyState.Visibility = Visibility.Collapsed;
        workArea.Visibility = Visibility.Visible;

        FillSpecList();
        RefreshGroups();
        reportButton.IsEnabled = true;
    }

    private static Dictionary<UiStatus, int> CountResults(CheckRun r)
    {
        var d = new Dictionary<UiStatus, int> { [UiStatus.Remarks] = 0, [UiStatus.Warnings] = 0, [UiStatus.Ok] = 0, [UiStatus.NotChecked] = 0 };
        foreach (var o in r.Specifications.SelectMany(s => s.Objects))
        {
            d[ToUi(o.Status)]++;
        }

        return d;
    }

    private static Dictionary<UiStatus, int> CountResults(SpecResult s)
    {
        var d = new Dictionary<UiStatus, int> { [UiStatus.Remarks] = 0, [UiStatus.Warnings] = 0, [UiStatus.Ok] = 0, [UiStatus.NotChecked] = 0 };
        foreach (var o in s.Objects)
        {
            d[ToUi(o.Status)]++;
        }

        return d;
    }

    private static UiStatus ToUi(CheckStatus s) => s switch
    {
        CheckStatus.Fail => UiStatus.Remarks,
        CheckStatus.Warning => UiStatus.Warnings,
        CheckStatus.Pass => UiStatus.Ok,
        _ => UiStatus.NotChecked,
    };

    private static void FillProportion(Grid bar, Dictionary<UiStatus, int> counts)
    {
        bar.ColumnDefinitions.Clear();
        bar.Children.Clear();
        var col = 0;
        foreach (var s in new[] { UiStatus.Remarks, UiStatus.Warnings, UiStatus.Ok, UiStatus.NotChecked })
        {
            if (counts[s] == 0)
            {
                continue;
            }

            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(counts[s], GridUnitType.Star) });
            var r = new Rectangle { Fill = Theme.Ink(s), Margin = new Thickness(0, 0, 2, 0) };
            Grid.SetColumn(r, col++);
            bar.Children.Add(r);
        }
    }

    private void SyncTiles()
    {
        foreach (var (status, (button, _)) in tileMap)
        {
            button.IsChecked = statusFilter == status;
        }
    }

    // =====================================================================
    // Списки
    // =====================================================================

    private void FillSpecList()
    {
        if (run is null)
        {
            return;
        }

        suppressSelection = true;
        specList.Items.Clear();
        specList.Items.Add(SpecItem(-1, "Все требования", $"{run.Specifications.Count} {Theme.Plural(run.Specifications.Count, "спецификация", "спецификации", "спецификаций")} файла IDS",
            run.Overall == OverallStatus.Fail ? Theme.Fail : run.Overall == OverallStatus.Pass ? Theme.Ok : Theme.Warn));
        foreach (var s in run.Specifications)
        {
            var c = CountResults(s);
            var (ink, meta) = DescribeSpec(s, c);
            specList.Items.Add(SpecItem(s.Specification.Index, s.Specification.DisplayName, meta, ink));
        }

        var selectIndex = specFilter < 0 ? 0 : run.Specifications.FindIndex(x => x.Specification.Index == specFilter) + 1;
        specList.SelectedIndex = Math.Max(0, selectIndex);
        specFilter = specList.SelectedItem is FrameworkElement { Tag: int idx } ? idx : -1;
        suppressSelection = false;
    }

    private static (SolidColorBrush Ink, string Meta) DescribeSpec(SpecResult s, Dictionary<UiStatus, int> c)
    {
        var n = s.ApplicableCount;
        return s.Status switch
        {
            SpecStatus.Fail => (Theme.Fail, $"{c[UiStatus.Remarks]} из {n} с замечаниями"),
            SpecStatus.Pass => (Theme.Ok, n == 1 ? "1 элемент без замечаний" : $"все {n} без замечаний"),
            SpecStatus.NotApplicable => (Theme.Muted, s.ObjectsOfClass > 0 ? "ни один элемент не попал в выборку, см. пояснение" : "нет применимых элементов"),
            SpecStatus.Partial => (Theme.Warn, $"проверено частично, {n} {Theme.Plural(n, "элемент", "элемента", "элементов")}"),
            _ => (Theme.Muted, ReportBuilder.StatusText(s.Status).ToLower(CultureInfo.GetCultureInfo("ru-RU"))),
        };
    }

    private static FrameworkElement SpecItem(int index, string name, string meta, SolidColorBrush ink)
    {
        var grid = new Grid { Tag = index };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new Rectangle { Fill = ink, Margin = new Thickness(0, 9, 0, 9) });

        var text = new StackPanel { Margin = new Thickness(12, 9, 16, 10) };
        var title = Theme.Text(name, 13, weight: index < 0 ? FontWeights.SemiBold : FontWeights.Normal);
        title.MaxHeight = 36;
        title.TextTrimming = TextTrimming.WordEllipsis;
        text.Children.Add(title);
        var m = Theme.Text(meta, 12, Theme.Ink2);
        m.Margin = new Thickness(0, 2, 0, 0);
        text.Children.Add(m);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        grid.ToolTip = name;
        return grid;
    }

    private void RefreshGroups()
    {
        groupList.Items.Clear();
        if (run is null)
        {
            return;
        }

        var spec = specFilter >= 0 ? run.Specifications.FirstOrDefault(s => s.Specification.Index == specFilter) : null;
        groupTitle.Text = spec is null ? "Элементы по всем требованиям" : "Элементы";
        groupSubtitle.Text = spec?.Specification.DisplayName ?? FilterCaption();
        if (spec is not null && statusFilter is not null)
        {
            groupSubtitle.Text += ", " + FilterCaption();
        }

        var groups = ReportBuilder.Groups(run)
            .Where(g => specFilter < 0 || g.SpecIndex == specFilter)
            .Where(g => statusFilter is null || ToUi(g.Status) == statusFilter)
            .ToList();
        foreach (var g in groups.Take(MaxGroupsShown))
        {
            groupList.Items.Add(GroupItem(g, showSpec: spec is null));
        }

        if (groups.Count > MaxGroupsShown)
        {
            groupList.Items.Add(new TextBlock
            {
                Text = $"Показаны первые {MaxGroupsShown} групп из {groups.Count}. Полный список есть в отчёте.",
                Foreground = Theme.Ink2,
                Margin = new Thickness(22, 10, 16, 10),
                TextWrapping = TextWrapping.Wrap,
                IsHitTestVisible = false,
            });
        }

        if (groups.Count == 0)
        {
            groupList.Items.Add(new TextBlock
            {
                Text = statusFilter is null ? "Нет применимых элементов." : "Нет элементов с таким результатом. Нажмите плитку ещё раз, чтобы снять фильтр.",
                Foreground = Theme.Ink2,
                Margin = new Thickness(22, 14, 16, 10),
                TextWrapping = TextWrapping.Wrap,
                IsHitTestVisible = false,
            });
        }

        details.Text = spec is null ? string.Empty : string.Join(Environment.NewLine, spec.Notes);
        if (string.IsNullOrEmpty(details.Text))
        {
            details.Text = "Выберите группу, чтобы увидеть все сообщения. Двойной щелчок показывает элементы в модели.";
        }
    }

    private string FilterCaption() => statusFilter switch
    {
        UiStatus.Remarks => "только с замечаниями",
        UiStatus.Warnings => "только с предупреждениями",
        UiStatus.Ok => "только выполненные",
        UiStatus.NotChecked => "только не проверенные",
        _ => "все результаты",
    };

    private static FrameworkElement GroupItem(ReportGroup g, bool showSpec)
    {
        var ink = Theme.Ink(ToUi(g.Status));
        var grid = new Grid { Tag = g };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var count = Theme.Text(g.ObjectIds.Count.ToString(CultureInfo.InvariantCulture), 22, ink, family: Theme.Display, wrap: TextWrapping.NoWrap);
        count.HorizontalAlignment = HorizontalAlignment.Right;
        count.VerticalAlignment = VerticalAlignment.Top;
        count.Margin = new Thickness(0, 7, 0, 0);
        grid.Children.Add(count);

        var text = new StackPanel { Margin = new Thickness(14, 9, 18, 10) };
        text.Children.Add(Theme.Text(g.GroupDisplay, 13.5, weight: FontWeights.SemiBold, wrap: TextWrapping.NoWrap));
        var ids = g.ObjectIds.Where(i => i > 0).Take(5).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        var metaParts = new List<string>();
        if (!string.IsNullOrEmpty(g.IfcClass))
        {
            metaParts.Add(g.IfcClass);
        }

        if (ids.Count > 0)
        {
            metaParts.Add("id " + string.Join(", ", ids) + (g.ObjectIds.Count > ids.Count ? " и др." : string.Empty));
        }

        if (showSpec)
        {
            metaParts.Add(g.Specification);
        }

        var meta = Theme.Text(string.Join(";  ", metaParts), 12, Theme.Ink2, wrap: TextWrapping.NoWrap);
        meta.Margin = new Thickness(0, 1, 0, 0);
        text.Children.Add(meta);

        var messages = g.Messages;
        var first = messages.FirstOrDefault() ?? (g.Status == CheckStatus.Pass ? "Требования выполнены." : string.Empty);
        if (messages.Count > 1)
        {
            first += $"  (ещё {messages.Count - 1})";
        }

        var msg = Theme.Text(Capitalize(first), 12.5);
        msg.Margin = new Thickness(0, 5, 0, 0);
        msg.MaxHeight = 36;
        msg.TextTrimming = TextTrimming.WordEllipsis;
        text.Children.Add(msg);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], CultureInfo.GetCultureInfo("ru-RU")) + s[1..];

    private IEnumerable<ReportGroup> SelectedGroups() => groupList.SelectedItems.OfType<FrameworkElement>().Select(e => e.Tag).OfType<ReportGroup>();

    private List<int> SelectedIds() => SelectedGroups().SelectMany(g => g.ObjectIds).Where(i => i > 0).Distinct().ToList();

    private List<int> FailureIds()
    {
        if (run is null)
        {
            return new List<int>();
        }

        return run.Specifications
            .Where(s => specFilter < 0 || s.Specification.Index == specFilter)
            .SelectMany(s => s.Objects.Where(o => o.Status == CheckStatus.Fail).Select(o => o.Object.Id))
            .Where(i => i > 0).Distinct().ToList();
    }

    private void OnGroupSelected()
    {
        var selected = SelectedGroups().ToList();
        if (selected.Count == 0)
        {
            return;
        }

        var lines = new List<string>();
        foreach (var g in selected.Take(3))
        {
            var n = g.ObjectIds.Count;
            lines.Add($"{g.GroupDisplay}{(string.IsNullOrEmpty(g.IfcClass) ? string.Empty : " (" + g.IfcClass + ")")}, {n} {Theme.Plural(n, "элемент", "элемента", "элементов")}. {g.Specification}");
            lines.AddRange(g.Messages.Select(m => "    " + Capitalize(m)));
        }

        if (selected.Count > 3)
        {
            lines.Add($"и ещё {selected.Count - 3} {Theme.Plural(selected.Count - 3, "группа", "группы", "групп")}");
        }

        var spec = run?.Specifications.FirstOrDefault(s => s.Specification.Index == selected[0].SpecIndex);
        if (spec is not null && spec.Notes.Count > 0)
        {
            lines.Add(string.Empty);
            lines.AddRange(spec.Notes);
        }

        details.Text = string.Join(Environment.NewLine, lines);
        if (autoShow.IsChecked == true)
        {
            Navigate(n => n.Show(SelectedIds()));
        }
    }

    // =====================================================================
    // Исходные данные
    // =====================================================================

    private void LoadSettings()
    {
        var map = Settings.DefaultIfcMapFolder();
        if (string.IsNullOrEmpty(settings.AttributeMappingPath) && File.Exists(Path.Combine(map, "export_attr_qto_pset.json")))
        {
            settings.AttributeMappingPath = Path.Combine(map, "export_attr_qto_pset.json");
        }

        if (string.IsNullOrEmpty(settings.TypeMappingPath) && File.Exists(Path.Combine(map, "export_type.json")))
        {
            settings.TypeMappingPath = Path.Combine(map, "export_type.json");
        }

        SelectScope(Math.Clamp(settings.Scope, 0, 2));
        strictSwitch.IsChecked = settings.StrictDataTypes;
        caseSwitch.IsChecked = settings.IgnoreCase;
        autoShow.IsChecked = settings.AutoShow;
        ShowIdsInfo();
        ShowMappingInfo();
    }

    private void SaveSettings()
    {
        settings.StrictDataTypes = strictSwitch.IsChecked == true;
        settings.IgnoreCase = caseSwitch.IsChecked == true;
        settings.Save();
    }

    private void ShowIdsInfo()
    {
        var path = settings.IdsPath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            idsRow.Set(path, "Не выбран", "Нажмите, чтобы выбрать файл", SourceState.Missing);
            runButton.IsEnabled = false;
            return;
        }

        try
        {
            var r = IdsReader.Load(path);
            var d = r.Document;
            var errors = r.Diagnostics.Count(x => x.Severity == DiagnosticSeverity.Error);
            var warns = r.Diagnostics.Count(x => x.Severity == DiagnosticSeverity.Warning);
            if (d is null || !r.CanRun)
            {
                idsRow.Set(path, Path.GetFileName(path), $"Файл не проходит проверку схемы: {errors} {Theme.Plural(errors, "ошибка", "ошибки", "ошибок")}", SourceState.Error);
                runButton.IsEnabled = true;
                return;
            }

            var specs = d.Specifications.Count;
            var versions = string.Join(", ", d.Specifications.SelectMany(s => s.IfcVersions).Distinct());
            var meta = $"{specs} {Theme.Plural(specs, "спецификация", "спецификации", "спецификаций")}, {d.RequirementCount} {Theme.Plural(d.RequirementCount, "требование", "требования", "требований")}";
            if (!string.IsNullOrEmpty(versions))
            {
                meta += ", " + versions;
            }

            if (errors + warns > 0)
            {
                meta += $". Замечаний к файлу: {errors + warns}";
            }

            idsRow.Set(path, string.IsNullOrWhiteSpace(d.Title) ? Path.GetFileName(path) : d.Title, meta, errors > 0 ? SourceState.Error : warns > 0 ? SourceState.Warning : SourceState.Ok);
            runButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            idsRow.Set(path, Path.GetFileName(path), "Не удалось прочитать: " + ex.Message, SourceState.Error);
            runButton.IsEnabled = false;
        }
    }

    private void ShowMappingInfo()
    {
        var map = Settings.DefaultIfcMapFolder();
        foreach (var (row, path) in new[] { (attrRow, settings.AttributeMappingPath), (typeRow, settings.TypeMappingPath) })
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                row.Set(path, "Не выбран", "Нажмите, чтобы выбрать файл", SourceState.Missing);
                continue;
            }

            var dir = Path.GetDirectoryName(path) ?? string.Empty;
            var where = string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), string.IsNullOrEmpty(map) ? string.Empty : Path.GetFullPath(map).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                ? "Из установки Renga"
                : "Папка " + Path.GetFileName(dir);
            row.Set(path, Path.GetFileName(path), where, SourceState.Ok);
        }
    }

    private void UpdateProjectName()
    {
        try
        {
            projectName.Text = app.HasProject()
                ? (string.IsNullOrEmpty(app.Project.FilePath) ? "Проект не сохранён" : Path.GetFileName(app.Project.FilePath)) + "    Renga " + app.VersionS
                : "Проект не открыт";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            projectName.Text = string.Empty;
        }
    }

    // =====================================================================
    // Проверка
    // =====================================================================

    private void RunCheck()
    {
        SaveSettings();
        UpdateProjectName();
        if (!File.Exists(settings.IdsPath))
        {
            Status("Выберите файл IDS.");
            return;
        }

        if (!File.Exists(settings.AttributeMappingPath) || !File.Exists(settings.TypeMappingPath))
        {
            Status("Выберите файлы сопоставления свойств и классов IFC.");
            return;
        }

        if (!app.HasProject())
        {
            Status("В Renga не открыт проект.");
            return;
        }

        var sw = Stopwatch.StartNew();
        Mouse.OverrideCursor = Cursors.Wait;
        runButton.IsEnabled = false;
        try
        {
            var ids = IdsReader.Load(settings.IdsPath);
            if (!ids.CanRun)
            {
                ShowIdsInvalid(ids);
                Status("Файл IDS недопустим, модель не проверялась.");
                return;
            }

            var attributes = AttributeMappingFile.Load(settings.AttributeMappingPath);
            var types = TypeMappingFile.Load(settings.TypeMappingPath);
            var reader = new RengaModelReader(app);
            var scope = (CheckScope)Math.Clamp(settings.Scope, 0, 2);
            var scopeName = scope switch { CheckScope.VisibleInActiveView => "видимые на активном виде", CheckScope.Selected => "выделенные", _ => "вся модель" };
            var description = $"{Path.GetFileName(app.Project.FilePath)}, {scopeName}, Renga {app.VersionS}";
            var model = new PreCheckModelBuilder(attributes, types).Build(reader.Read(scope, includeProjectEntities: scope == CheckScope.WholeModel), description);
            model.Fingerprint["renga.version"] = app.VersionS;
            model.Fingerprint["project"] = app.Project.FilePath ?? string.Empty;
            var readTime = sw.Elapsed;

            var engine = new IdsEngine(new EngineOptions { PredictedDataTypeIsFailure = strictSwitch.IsChecked == true, IgnoreCase = caseSwitch.IsChecked == true });
            run = engine.Run(ids, model);
            run.Duration = sw.Elapsed;
            Log.Write($"Проверка: объектов {model.Objects.Count}, спецификаций {run.Specifications.Count}, чтение {readTime.TotalSeconds:0.00} с, всего {sw.Elapsed.TotalSeconds:0.00} с");

            specFilter = -1;
            ShowResults(sw.Elapsed);
            var unmapped = model.Objects.Count(o => o.ClassOrigin == Core.Model.ClassOrigin.NotMapped);
            Status(unmapped > 0
                ? $"Готово. У {unmapped} {Theme.Plural(unmapped, "элемента", "элементов", "элементов")} нет класса IFC в сопоставлении, они не попадают под требования."
                : "Готово. Выберите группу и нажмите «Показать», чтобы найти элементы в модели.");
        }
        catch (Exception ex)
        {
            Log.Write("RunCheck: " + ex);
            Status("Проверка не выполнена: " + ex.Message);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            runButton.IsEnabled = true;
        }
    }

    private void Navigate(Func<RengaNavigator, string> action)
    {
        try
        {
            if (!app.HasProject())
            {
                Status("В Renga не открыт проект.");
                return;
            }

            Status(action(navigator));
        }
        catch (Exception ex)
        {
            Log.Write("Navigate: " + ex);
            Status("Не удалось показать элементы: " + ex.Message);
        }
    }

    private void SaveReport(string kind)
    {
        if (run is null)
        {
            return;
        }

        var baseName = $"IDS_{Path.GetFileNameWithoutExtension(app.Project.FilePath ?? "model")}_{DateTime.Now:yyyyMMdd_HHmm}";
        var dlg = new SaveFileDialog
        {
            FileName = baseName + "." + kind,
            Filter = kind switch
            {
                "html" => "HTML (*.html)|*.html",
                "xlsx" => "Excel (*.xlsx)|*.xlsx",
                "json" => "JSON (*.json)|*.json",
                _ => "CSV (*.csv)|*.csv",
            },
            InitialDirectory = Directory.Exists(settings.ReportFolder) ? settings.ReportFolder : Path.GetDirectoryName(app.Project.FilePath ?? string.Empty) ?? string.Empty,
        };
        if (dlg.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            switch (kind)
            {
                case "html": HtmlReport.Write(run, dlg.FileName); break;
                case "xlsx": XlsxReport.Write(run, dlg.FileName); break;
                case "json": JsonReport.Write(run, dlg.FileName); break;
                default: CsvReport.Write(run, dlg.FileName); break;
            }

            settings.ReportFolder = Path.GetDirectoryName(dlg.FileName) ?? string.Empty;
            SaveSettings();
            Status("Отчёт сохранён: " + dlg.FileName);
            if (kind == "html")
            {
                Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            Log.Write("SaveReport: " + ex);
            Status("Отчёт не сохранён: " + ex.Message);
        }
    }

    private void Status(string text) => statusText.Text = text;

    // =====================================================================
    // Строка источника данных (IDS, сопоставления)
    // =====================================================================

    private enum SourceState
    {
        Missing,
        Ok,
        Warning,
        Error,
    }

    private sealed class SourceRow
    {
        private readonly TextBlock name = Theme.Text(string.Empty, 13.5, weight: FontWeights.SemiBold, wrap: TextWrapping.NoWrap);
        private readonly TextBlock meta = Theme.Text(string.Empty, 12, Theme.Ink2);
        private readonly Ellipse dot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 6, 2, 0) };
        private readonly string filter;
        private string path = string.Empty;

        public SourceRow(string icon, string title, string filter)
        {
            this.filter = filter;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var ic = Theme.Icon(icon, Theme.Slate, 18);
            ic.VerticalAlignment = VerticalAlignment.Top;
            ic.Margin = new Thickness(0, 2, 0, 0);
            grid.Children.Add(ic);

            var text = new StackPanel();
            text.Children.Add(Theme.Text(title, 12, Theme.Ink2, wrap: TextWrapping.NoWrap));
            name.Margin = new Thickness(0, 1, 0, 0);
            text.Children.Add(name);
            meta.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(meta);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            Grid.SetColumn(dot, 2);
            grid.Children.Add(dot);

            Button = new Button
            {
                Style = Theme.FlatStyle(typeof(Button), Brushes.Transparent, Theme.Hover, Theme.Pressed, Theme.Graphite, new CornerRadius(7), content: HorizontalAlignment.Stretch),
                Content = grid,
                Padding = new Thickness(10, 9, 10, 9),
                Margin = new Thickness(0, 0, 0, 2),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            Button.Click += (_, _) => Pick();
        }

        public event Action<string>? Picked;

        public Button Button { get; }

        public void Set(string fullPath, string displayName, string description, SourceState state)
        {
            path = fullPath ?? string.Empty;
            name.Text = displayName;
            name.Foreground = state == SourceState.Missing ? Theme.Ink2 : Theme.Graphite;
            meta.Text = description;
            dot.Fill = state switch
            {
                SourceState.Ok => Theme.Ok,
                SourceState.Warning => Theme.Warn,
                SourceState.Error => Theme.Fail,
                _ => Theme.Track,
            };
            Button.ToolTip = string.IsNullOrEmpty(path) ? "Выбрать файл" : path + Environment.NewLine + "Нажмите, чтобы выбрать другой файл";
        }

        private void Pick()
        {
            var dlg = new OpenFileDialog { Filter = filter, CheckFileExists = true };
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                dlg.InitialDirectory = Path.GetDirectoryName(path);
            }

            if (dlg.ShowDialog(Window.GetWindow(Button)) == true)
            {
                Picked?.Invoke(dlg.FileName);
            }
        }
    }
}
