using System.Windows.Interop;
using Renga;

namespace RengaIdsChecker.Plugin;

/// <summary>Точка входа плагина: кнопка «IDS Checker» на основной панели Renga.</summary>
public sealed class IdsCheckerPlugin : IPlugin
{
    private readonly List<IDisposable> subscriptions = new();
    private IApplication? app;
    private string pluginFolder = string.Empty;
    private MainWindow? window;

    public bool Initialize(string pluginFolder)
    {
        try
        {
            this.pluginFolder = pluginFolder;
            Log.Write($"Initialize: папка {pluginFolder}");
            app = new global::Renga.Application();
            var ui = app.UI;

            var action = ui.CreateAction();
            action.DisplayName = "IDS Checker";
            action.ToolTip = "Проверка модели по IDS: предпроверка до экспорта IFC по файлам сопоставления";
            var iconPath = Path.Combine(pluginFolder, "ids_checker_24.png");
            if (File.Exists(iconPath))
            {
                var image = ui.CreateImage();
                image.LoadFromFile(iconPath);
                action.Icon = image;
            }

            var events = new ActionEventSource(action);
            events.Triggered += (_, _) => ShowWindow();
            subscriptions.Add(events);

            var panel = ui.CreateUIPanelExtension();
            panel.AddToolButton(action);
            ui.AddExtensionToPrimaryPanel(panel);
            Log.Write($"Initialize: готово, Renga {app.VersionS}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Initialize: ошибка " + ex);
            return false;
        }
    }

    public void Stop()
    {
        try
        {
            window?.Close();
        }
        catch (Exception ex)
        {
            Log.Write("Stop: " + ex.Message);
        }

        foreach (var s in subscriptions)
        {
            s.Dispose();
        }

        subscriptions.Clear();
        Log.Write("Stop");
    }

    private void ShowWindow()
    {
        try
        {
            if (app is null)
            {
                return;
            }

            if (window is { IsLoaded: true })
            {
                window.Activate();
                return;
            }

            window = new MainWindow(app, pluginFolder);
            var owner = app.GetMainWindowHandle();
            if (owner != 0)
            {
                new WindowInteropHelper(window).Owner = new IntPtr(owner);
            }

            window.Closed += (_, _) => window = null;
            window.Show();
        }
        catch (Exception ex)
        {
            Log.Write("ShowWindow: " + ex);
            app?.UI.ShowMessageBox(MessageIcon.MessageIcon_Error, "IDS Checker", "Не удалось открыть окно: " + ex.Message);
        }
    }
}

/// <summary>Журнал плагина: %LOCALAPPDATA%\RengaIdsChecker\logs\plugin.log.</summary>
public static class Log
{
    private static readonly object Sync = new();

    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RengaIdsChecker", "logs");

    public static void Write(string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(Path.Combine(Folder, "plugin.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
