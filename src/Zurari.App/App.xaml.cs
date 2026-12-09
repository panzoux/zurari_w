using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using Zurari.Controls;
using Zurari.Runtime;

namespace Zurari.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
internal partial class ZurariApp : Application
{
    // NOTE: bypassing WPF's WISP stylus/touch promotion (DisableStylusAndTouchSupport) was tried
    // here and did NOT stop the occasionally-dropped touchpad WM_LBUTTONUP (live logs still showed
    // the synthesized-release recovery firing), proving the loss happens below WPF - in the
    // driver/OS input delivery. The switch was removed again to keep touch-screen behavior stock;
    // the recovery in ColumnView (move-observed release + release watchdog) is the real fix.

    /// <summary>
    /// Command-line switch that turns on the opt-in input-pipeline diagnostic tracing: sets
    /// <see cref="ColumnBrowser.InputTraceEnabled"/>, opens the log file via
    /// <see cref="DebugLog.Enable"/>, and attaches a <see cref="DebugLogTraceListener"/> so every
    /// <see cref="Trace"/> line from the input pipeline is forwarded there. Added to diagnose a bug
    /// where a touchpad's physical left button sometimes selects a row but never enters the
    /// directory. This must run before <see cref="MainWindow"/> is constructed (i.e. before
    /// <see cref="Application.OnStartup"/> triggers the <c>StartupUri</c>-driven window creation)
    /// so startup-time dispatches are captured too.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (Array.IndexOf(e.Args, "--debug-input") >= 0)
        {
            ColumnBrowser.InputTraceEnabled = true;

            // Zurari.App may not touch System.IO.File/Directory directly (BannedSymbols.txt) -
            // Path is allowed, so only the destination STRING is built here; DebugLog (in
            // Zurari.Runtime) does the actual file I/O.
            var logPath = Path.Combine(Path.GetTempPath(), "zurari-input.log");
            DebugLog.Enable(logPath);
            Trace.Listeners.Add(new DebugLogTraceListener());

            // Which binary wrote this log. A stale publish/ build has been mistaken for the current
            // code before (plan record 6c-6), and a log read against the wrong binary is worse than
            // none. The informational version carries the commit hash the SDK embeds.
            var version = typeof(ZurariApp).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
            Trace.WriteLine($"[app] start version={version} exe={Environment.ProcessPath}");
        }

        base.OnStartup(e);
    }
}
