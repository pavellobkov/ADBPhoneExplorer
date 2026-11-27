using Avalonia.Threading;

namespace ADBPhoneExplorer.App.Services;

/// <summary>
/// Сторож UI-потока: пока приложение живо, UI-поток отмечается раз в секунду. Фоновый поток
/// проверяет отметку и, если UI-поток молчит дольше порога (признак зависания именно
/// приложения), пишет последний этап в диагностику и закрывает приложение — чтобы оно
/// не «держало» за собой рабочий стол и было чем ребутить.
/// </summary>
/// <remarks>
/// Сторож не срабатывает, если сам фоновый поток тоже простаивал: значит, машина спала или
/// подтормаживала целиком, и это не наше зависание. Срабатывает только когда система
/// работает, а UI-поток приложения — нет.
/// </remarks>
public static class UiWatchdog
{
    /// <summary>Сколько секунд молчания UI-потока считаем зависанием.</summary>
    private const int StallSeconds = 60;

    /// <summary>Проверка сторожа: раз в 2 секунды.</summary>
    private const int CheckMilliseconds = 2000;

    /// <summary>Если сам сторож простоял дольше — система стояла, не трогаем приложение.</summary>
    private const int SelfStallMilliseconds = 15_000;

    private static readonly object Sync = new();
    private static long _lastBeat;
    private static bool _started;

    /// <summary>Запускает сторож (идемпотентно). Вызывается один раз при старте приложения.</summary>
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

            // Если простоял сам сторож — стояла вся машина (сон/подтормаживание), это не наш случай.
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

            // Не держим рабочий стол в заложниках: закрываемся.
            Environment.Exit(3);
        }
    }
}
