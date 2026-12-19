namespace DailyReport.Services.Kpp;

/// <summary>
/// Фоновый обработчик изменений нашей БД: собирает серию сигналов в одно
/// обновление (короткая задержка), пересобирает снимок КПП и рассылает его
/// подписчикам SSE.
/// </summary>
public sealed class KppSnapshotRefreshWorker : BackgroundService
{
    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(200);

    private readonly KppChangeSignal _signal;
    private readonly KppSnapshotHub _hub;
    private readonly ILogger<KppSnapshotRefreshWorker> _logger;

    public KppSnapshotRefreshWorker(
        KppChangeSignal signal,
        KppSnapshotHub hub,
        ILogger<KppSnapshotRefreshWorker> logger)
    {
        _signal = signal;
        _hub = hub;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (await _signal.Reader.WaitToReadAsync(stoppingToken))
            {
                while (_signal.Reader.TryRead(out _))
                {
                    // Склеиваем пачку изменений в одно обновление.
                }

                await Task.Delay(DebounceDelay, stoppingToken);

                while (_signal.Reader.TryRead(out _))
                {
                    // Изменения, пришедшие за время задержки, тоже поглощаем.
                }

                await _hub.RefreshAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Штатная остановка приложения.
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Фоновое обновление снимка КПП остановлено с ошибкой.");
        }
    }
}
