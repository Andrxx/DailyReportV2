using System.Collections.Concurrent;
using System.Threading.Channels;

namespace DailyReport.Services.Kpp;

/// <summary>
/// Подписка SSE-клиента на текущий снимок КПП. При отключении освобождается
/// и удаляет канал из хаба.
/// </summary>
public sealed class KppSnapshotSubscription : IDisposable
{
    private readonly Action<Guid> _unsubscribe;
    private bool _disposed;

    internal KppSnapshotSubscription(
        Guid id,
        KppVisitSheetSnapshot snapshot,
        ChannelReader<KppVisitSheetSnapshot> reader,
        Action<Guid> unsubscribe)
    {
        Id = id;
        Snapshot = snapshot;
        Reader = reader;
        _unsubscribe = unsubscribe;
    }

    public Guid Id { get; }

    public KppVisitSheetSnapshot Snapshot { get; }

    public ChannelReader<KppVisitSheetSnapshot> Reader { get; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _unsubscribe(Id);
    }
}

/// <summary>
/// Хаб текущего снимка КПП. Хранит только последний снимок и список
/// SSE-подписчиков; историю не ведёт. При изменении данных версия снимка
/// меняется, и новый снимок рассылается всем подключённым клиентам.
/// </summary>
public sealed class KppSnapshotHub
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<KppSnapshotHub> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, Channel<KppVisitSheetSnapshot>> _subscribers = new();

    private KppVisitSheetSnapshot? _current;

    public KppSnapshotHub(
        IServiceScopeFactory scopeFactory,
        ILogger<KppSnapshotHub> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <summary>
    /// Подписывает SSE-клиента и сразу возвращает ему текущий снимок.
    /// </summary>
    public async Task<KppSnapshotSubscription> SubscribeAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            var snapshot = _current ?? await BuildSnapshotAsync(cancellationToken);
            _current = snapshot;

            var channel = Channel.CreateBounded<KppVisitSheetSnapshot>(
                new BoundedChannelOptions(1)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.DropOldest
                });

            var id = Guid.NewGuid();
            _subscribers[id] = channel;

            return new KppSnapshotSubscription(
                id,
                snapshot,
                channel.Reader,
                Unsubscribe);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var channel))
        {
            channel.Writer.TryComplete();
        }
    }

    /// <summary>
    /// Пересобирает снимок из нашей БД и, если содержимое изменилось,
    /// отправляет его всем подписчикам. Если версия не изменилась, событие
    /// не рассылается.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            var snapshot = await BuildSnapshotAsync(cancellationToken);
            var changed = _current is null
                || !string.Equals(_current.Version, snapshot.Version, StringComparison.Ordinal);

            _current = snapshot;

            if (!changed)
            {
                return;
            }

            foreach (var channel in _subscribers.Values)
            {
                // Ёмкость канала 1: если клиент не успевает читать, сохранится
                // самый свежий снимок, а промежуточные будут вытеснены.
                channel.Writer.TryWrite(snapshot);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Не удалось пересобрать снимок КПП для рассылки SSE.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<KppVisitSheetSnapshot> BuildSnapshotAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<KppVisitSheetService>();
        return await service.BuildAsync(cancellationToken);
    }
}
