using System.Threading.Channels;

namespace DailyReport.Services.Kpp;

/// <summary>
/// Сигнал «в нашей БД были успешные изменения» для фонового обновления
/// снимка КПП. Несколько сохранений подряд схлопываются в один сигнал.
/// </summary>
public sealed class KppChangeSignal
{
    private readonly Channel<bool> _changes = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite
        });

    public ChannelReader<bool> Reader => _changes.Reader;

    public void Notify() => _changes.Writer.TryWrite(true);
}
