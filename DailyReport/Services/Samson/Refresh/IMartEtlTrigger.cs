namespace DailyReport.Services.Samson.Refresh
{
    /// <summary>
    /// Узкий контракт запуска ETL витрины. Реализация скрывает транспорт:
    /// для МИАС ETL идёт по таймеру сисадмина (наш запуск — no-op, просто
    /// перечитываем текущий срез), для витрины сводки нужен on-demand запуск,
    /// способ которого ещё не согласован.
    /// </summary>
    public interface IMartEtlTrigger
    {
        MartRefreshSource Source { get; }

        Task<MartTriggerResult> TriggerAsync(
            DateOnly reportDate,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Ждёт, пока признак свежести среза изменится относительно предыдущего.
        /// Возвращает <c>false</c>, если за отведённое время срез не обновился.
        /// </summary>
        Task<bool> WaitUntilFreshAsync(
            MartTriggerResult trigger,
            DateTimeOffset? previousDataAsOf,
            TimeSpan timeout,
            CancellationToken cancellationToken = default);
    }
}
