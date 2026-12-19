using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DailyReport.Services.Kpp;

/// <summary>
/// После любого успешного сохранения в нашу SQLite подаёт сигнал на
/// пересборку снимка КПП. Так изменения пациентов, в том числе статусы
/// посещений и разрешения выхода, а также импорт витрины автоматически
/// доходят до PWA по SSE.
/// </summary>
public sealed class KppSaveChangesInterceptor : SaveChangesInterceptor
{
    private readonly KppChangeSignal _signal;

    public KppSaveChangesInterceptor(KppChangeSignal signal)
    {
        _signal = signal;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (result > 0)
        {
            _signal.Notify();
        }

        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        if (result > 0)
        {
            _signal.Notify();
        }

        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }
}
