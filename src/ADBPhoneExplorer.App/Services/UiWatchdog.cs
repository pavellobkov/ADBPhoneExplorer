using Avalonia.Threading;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// UI thread watchdog: while the application is alive, the UI thread ticks once a second. A background thread
/// checks the tick and, if the UI thread stays silent longer than the threshold (a sign that the
/// application itself is hung), writes the last stage to diagnostics and closes the application — so that it
/// does not hold the desktop hostage and there is something to reboot.
/// </summary>
/// <remarks>
/// The watchdog does not fire if the background thread itself was idle: that means the machine was asleep or
/// lagging as a whole, and this is not our hang. It fires only when the system
/// is running, but the application's UI thread is not.
/// </remarks>
public static class UiWatchdog
{
    /// <summary>How many seconds of UI thread silence count as a hang.</summary>
    private const int StallSeconds = 60;

    /// <summary>Watchdog check: once every 2 seconds.</summary>
    private const int CheckMilliseconds = 2000;

    /// <summary>If the watchdog itself was idle longer — the system was stalled, leave the application alone.</summary>
    private const int SelfStallMilliseconds = 15_000;

    private static readonly object Sync = new();
    private static long _lastBeat;
    private static bool _started;

    /// <summary>Starts the watchdog (idempotent). Called once at application startup.</summary>
    public static void Start()
    {
        lock (Sync)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            _lastBeat = Environment.TickCount64;

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => Interlocked.Exchange(ref _lastBeat, Environment.TickCount64);
            timer.Start();

            var thread = new Thread(Loop)
            {
                IsBackground = true,
                Name = "UI hang watchdog"
            };
            thread.Start();

            DiagnosticsLog.Mark("сторож UI-потока запущен");
        }
    }

    private static void Loop()
    {
        var lastSelfTick = Environment.TickCount64;

        while (true)
        {
            Thread.Sleep(CheckMilliseconds);

            var now = Environment.TickCount64;
            var selfGap = now - lastSelfTick;
            lastSelfTick = now;

            // If the watchdog itself was idle — the whole machine was stalled (sleep/lag), which is not our case.
            if (selfGap > SelfStallMilliseconds)
            {
                continue;
            }

            var silence = now - Interlocked.Read(ref _lastBeat);
            if (silence < StallSeconds * 1000L)
            {
                continue;
            }

            DiagnosticsLog.Mark("UI-ПОТОК ЗАВИС", $"молчит {silence / 1000} с, последний этап: {DiagnosticsLog.CurrentStage}");

            // Do not hold the desktop hostage: shut down.
            Environment.Exit(3);
        }
    }
}
