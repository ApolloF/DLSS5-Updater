using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using DLSSUpdater.Core;

namespace DLSSUpdater;

public partial class App : Application
{
    /// <summary>Passed by <see cref="RestartElevated"/>: wait for the old process to let go of the instance lock.</summary>
    private const string RestartedArg = "--restarted";

    private SingleInstance? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        // First so that the early dialogs speak the Windows language; the saved choice follows once the data folder is settled.
        var langArg = LanguageArg(e.Args);
        Loc.Apply(langArg);
        if (e.Args.Contains("--unregister-addon"))
        {
            // Run by the uninstaller so old add-on links from earlier versions get cleaned up; only removes the link when it points at this exe.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            // Don't move anything here, and don't let the log line create an empty new folder next to the old data.
            if (!Directory.Exists(AppPaths.Root) && Directory.Exists(AppPaths.LegacyRoot)) AppPaths.Root = AppPaths.LegacyRoot;
            try { Addon.AddonRegistration.UnregisterIfThisExe(); }
            catch (Exception ex) { Log.Error("Remove old add-on link", ex); }
            Shutdown();
            return;
        }
        if (e.Args.Contains(VulkanLayerCommand.Verb))
        {
            // The elevated step of the Vulkan layer install (started with "runas" from Settings → ReShade): no window, the result is the exit code.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(VulkanLayerCommand.Run(e.Args, new WindowsVulkanLayerHost()));
            return;
        }
        // Made-up games for screenshots and trying the interface; see Core/Demo.cs. The demo has its own temp data folder,
        // so it may run next to a normal instance, but only one demo at a time (each start wipes that folder).
        var demo = e.Args.Contains("--demo");
        var copy = demo ? null : AppPaths.TempRootArg(e.Args);
        _instance = SingleInstance.TryAcquire(demo ? SingleInstance.DemoName : copy is not null ? SingleInstance.TempRootName : SingleInstance.DefaultName,
            e.Args.Contains(RestartedArg) ? TimeSpan.FromSeconds(15) : TimeSpan.Zero);
        if (_instance is null)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (demo)
            {
                // A screenshot run is unattended: exit with an error code instead of waiting on a dialog.
                if (Demo.ScreenshotArg(e.Args) is null) Views.Dialog.Show("DLSS5 Updater", Loc.T("A_DLSS5_Updater_demo_is_already"));
                Shutdown(1);
            }
            else
            {
                if (!SingleInstance.ActivateOther()) Views.Dialog.Show("DLSS5 Updater", Loc.T("DLSS5_Updater_is_already_running"));
                Shutdown();
            }
            return;
        }
        // Before anything logs: Log creates the data folder, which would block the move.
        if (copy is not null) AppPaths.Root = copy;
        else if (!demo)
        {
            var legacy = AppPaths.LegacyRoot;
            var target = AppPaths.Root;
            var pending = !Directory.Exists(target) && Directory.Exists(legacy);
            AppPaths.Root = AppPaths.Migrate(legacy, target);
            if (pending)
            {
                if (AppPaths.Root == target) Log.Info($"Moved data folder from {legacy} to {target}");
                else Log.Warn($"Could not move {legacy} to {target}; using the old folder this time.");
            }
            else if (Directory.Exists(legacy) && Directory.EnumerateFileSystemEntries(legacy).Any())
                Log.Warn($"Both {legacy} and {target} exist; using {target}. Settings in the old folder are not read.");
        }
        Loc.Apply(langArg ?? AppSettings.Load().Language);
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag)));
        DispatcherUnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Background task failed", args.Exception);
            args.SetObserved();
        };
        if (!demo && copy is null && StartPendingUpdate()) return;
        // Inside the handler's reach: a locked demo folder shows a message instead of crashing the process.
        if (demo) Demo.Enable(screenshotDir: Demo.ScreenshotArg(e.Args));
        base.OnStartup(e);
        Views.WheelGuard.Register();
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Before base.OnExit raises Exit: a self-update started from there needs the lock gone (setup checks AppMutex).
        ReleaseInstance();
        base.OnExit(e);
    }

    private void ReleaseInstance()
    {
        _instance?.Dispose();
        _instance = null;
    }

    /// <summary>
    /// Automatic updates: an update downloaded and verified last session that didn't get to install on exit installs
    /// now, before the window opens; setup or the new portable exe starts the app again. True when this process should end.
    /// </summary>
    private bool StartPendingUpdate()
    {
        if (!AppUpdate.CanSelfInstall(BuildFlags.LecramChannel) || Environment.ProcessPath is not { } exe) return false;
        if (!AppUpdater.ApplyPending(AppSettings.Load(), exe, relaunch: true, ReleaseInstance))
        {
            // Released just before a start that then failed: take the lock back, or leave if another copy got it.
            _instance ??= SingleInstance.TryAcquire(SingleInstance.DefaultName, TimeSpan.Zero);
            if (_instance is not null) return false;
        }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Shutdown();
        return true;
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled", e.Exception);
        Views.Dialog.Show(Loc.T("Something_went_wrong"), Loc.T("DLSS5_Updater_kept_running_The_details"));
        e.Handled = true;
        // Failed before the main window was up: nothing would ever close the process.
        if (MainWindow is not { IsLoaded: true }) Shutdown(1);
    }

    /// <summary>--lang xx or --lang=xx: runs this session in that language without changing the saved choice (screenshots, testing).</summary>
    private static string? LanguageArg(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--lang=", StringComparison.Ordinal)) return args[i]["--lang=".Length..];
            if (args[i] == "--lang" && i + 1 < args.Length) return args[i + 1];
        }
        return null;
    }

    /// <summary>Starts the app again (after a language change) once this process has let go of the instance lock.</summary>
    public static void Restart()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, RestartedArg) { UseShellExecute = true });
            Current.Shutdown();
        }
        catch (Win32Exception ex)
        {
            Log.Error("Restart", ex);
        }
    }

    public static void RestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, RestartedArg) { UseShellExecute = true, Verb = "runas" });
            Current.Shutdown();
        }
        catch (Win32Exception)
        {
            // UAC prompt declined.
        }
    }
}
