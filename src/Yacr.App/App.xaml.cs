using System.Windows;
using Yacr.Core;

namespace Yacr.App;

public partial class App : Application
{
    private AppServices? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Everything written to the console or to Trace lands in the Log tab.
        Console.SetOut(new AppLogWriter());
        Console.SetError(new AppLogWriter());
        System.Diagnostics.Trace.Listeners.Add(
            new System.Diagnostics.TextWriterTraceListener(new AppLogWriter()));

        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Unhandled UI exception", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error($"Unhandled exception: {args.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };

        bool automation = e.Args.Any(a => a.StartsWith("--screenshot", StringComparison.Ordinal) || a == "--selftest");
        MainWindow window;
        try
        {
            _services = new AppServices();
            window = new MainWindow(_services, automation);
        }
        catch (Exception ex)
        {
            // No window yet: without this the process would linger, invisible.
            AppLog.Error("Startup failed", ex);
            if (!automation)
                MessageBox.Show($"YetAnotherChatReader could not start:\n\n{ex.Message}", "YetAnotherChatReader",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        MainWindow = window;
        window.Show();

        int Number(string name, int fallback)
        {
            int at = Array.IndexOf(e.Args, name);
            return at >= 0 && at + 1 < e.Args.Length && int.TryParse(e.Args[at + 1], out int n) ? n : fallback;
        }

        if (e.Args.Contains("--demo")) window.ShowDemo();

        int shot = Array.IndexOf(e.Args, "--screenshot");
        if (shot >= 0 && shot + 1 < e.Args.Length)
            window.RenderToPngAndClose(e.Args[shot + 1], Number("--tab", 0));

        int settingsShot = Array.IndexOf(e.Args, "--screenshot-chat-settings");
        if (settingsShot >= 0 && settingsShot + 1 < e.Args.Length)
            window.RenderChatSettingsAndClose(e.Args[settingsShot + 1], Number("--page", 0));

        int dialogShot = Array.IndexOf(e.Args, "--screenshot-dialog");
        int dialogName = Array.IndexOf(e.Args, "--dialog");
        if (dialogShot >= 0 && dialogShot + 1 < e.Args.Length && dialogName >= 0 && dialogName + 1 < e.Args.Length)
            window.RenderDialogAndClose(e.Args[dialogShot + 1], e.Args[dialogName + 1]);

        int selfTest = Array.IndexOf(e.Args, "--selftest");
        if (selfTest >= 0 && selfTest + 1 < e.Args.Length)
            window.RunSelfTestAndClose(e.Args[selfTest + 1]);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
