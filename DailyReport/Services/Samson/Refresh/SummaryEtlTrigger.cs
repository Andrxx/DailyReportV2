namespace DailyReport.Services.Samson.Refresh
{
    /// <summary>
    /// Триггер для витрины сводки (<c>mart_patient_slice</c>).
    ///
    /// Требование пользователя: эта витрина обновляется ТОЛЬКО по запросу,
    /// обновление по таймеру неприемлемо. HTTP-АПИ админ не делает, поэтому
    /// способ запуска ETL ещё не согласован (служебная таблица заявок,
    /// PostgreSQL-функция, NOTIFY или файл-метка — см.
    /// <c>docs/samson/mart-refresh-debounce.md</c> § 7.1).
    ///
    /// Пока транспорт не выбран, триггер работает как no-op: в мок-режиме срез
    /// живёт сеансом загрузчика (см. <c>MockSamsonMartReader.SessionDataAsOf</c>),
    /// поэтому перечитывание витрины отдаёт ТО ЖЕ время фиксации, пока сеанс
    /// не сменился. Когда админ согласует механизм, меняется ТОЛЬКО этот класс —
    /// gate, сервис и страницы остаются без изменений.
    /// </summary>
    public sealed class SummaryEtlTrigger : IMartEtlTrigger
    {
        public MartRefreshSource Source => MartRefreshSource.Summary;

        public Task<MartTriggerResult> TriggerAsync(
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            // Транспорт запуска ETL ещё не согласован; в мок-режиме он не нужен.
            return Task.FromResult(MartTriggerResult.Ok());
        }

        public Task<bool> WaitUntilFreshAsync(
            MartTriggerResult trigger,
            DateTimeOffset? previousDataAsOf,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            // Ожидания нет: срез мока фиксирован на время сеанса загрузчика,
            // а боевой транспорт получит своё ожидание вместе с механизмом запуска ETL.
            return Task.FromResult(true);
        }
    }
}
