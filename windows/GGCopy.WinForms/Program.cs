namespace GGCopy;

internal static class Program
{
    /// <summary>Single-instance guard: a second launch would run two capture pipelines and corrupt the overlay.</summary>
    private static Mutex? _mutex;

    [STAThread]
    private static void Main(string[] args)
    {
        _mutex = new Mutex(true, "Global\\GGCopy_SingleInstance_{7D3E9B0A-5C6F-4B2E-9A1D-0C2E4F6A8B9C}", out var created);
        if (!created)
        {
            // Another copy is already running (e.g. launched from a different install path, or the
            // user double-clicked again). Bringing that one forward is far more useful than
            // silently doing nothing — and it guarantees exactly ONE tray icon.
            GGCopy.Core.GGLog.Write("second instance; activating the running one");
            InstanceSignaler.ActivateExisting();
            return;
        }
        InstanceSignaler.CreateListener();

        // Route every unhandled exception to the log so crashes are diagnosable without a debugger.
        Application.ThreadException += (_, e) => GGCopy.Core.GGLog.Write("UNHANDLED (ui): " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            GGCopy.Core.GGLog.Write("UNHANDLED (domain): " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            GGCopy.Core.GGLog.Write("UNHANDLED (task): " + e.Exception);

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.Run(new GGCopyContext());
    }
}