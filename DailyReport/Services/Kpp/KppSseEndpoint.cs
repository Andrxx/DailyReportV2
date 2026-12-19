using System.Text.Json;

namespace DailyReport.Services.Kpp;

/// <summary>
/// SSE-поток текущего снимка КПП. При подключении сразу отдаёт текущий
/// снимок, затем присылает новые снимки при изменении нашей БД; раз в
/// 15 секунд — heartbeat-комментарий. История событий не хранится.
/// </summary>
public static class KppSseEndpoint
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    public static async Task StreamAsync(
        HttpContext context,
        KppSnapshotHub hub,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.ContentType = "text/event-stream; charset=utf-8";
        context.Response.Headers["X-Accel-Buffering"] = "no";

        await context.Response.Body.FlushAsync(cancellationToken);

        var subscription = await hub.SubscribeAsync(cancellationToken);

        try
        {
            await WriteSnapshotAsync(context.Response, subscription.Snapshot, cancellationToken);

            while (!cancellationToken.IsCancellationRequested)
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(HeartbeatInterval);

                bool hasData;

                try
                {
                    hasData = await subscription.Reader.WaitToReadAsync(timeoutCts.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    await context.Response.WriteAsync(": heartbeat\n\n", cancellationToken);
                    await context.Response.Body.FlushAsync(cancellationToken);
                    continue;
                }

                if (!hasData)
                {
                    break;
                }

                while (subscription.Reader.TryRead(out var snapshot))
                {
                    await WriteSnapshotAsync(context.Response, snapshot, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Клиент отключился или приложение останавливается.
        }
        finally
        {
            subscription.Dispose();
        }
    }

    private static async Task WriteSnapshotAsync(
        HttpResponse response,
        KppVisitSheetSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(snapshot, JsonOptions);
        await response.WriteAsync(
            $"id: {snapshot.Version}\nevent: snapshot\ndata: {json}\n\n",
            cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }
}
