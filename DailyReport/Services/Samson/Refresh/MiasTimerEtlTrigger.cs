namespace DailyReport.Services.Samson.Refresh
{
    /// <summary>
    /// Триггер для витрины МИАС (<c>fact_active_movement</c>).
    ///
    /// ETL этой витрины запускается сисадмином по таймеру каждые 15 минут.
    /// Наш сервер не может и не должен его инициировать: доступ только на
    /// <c>SELECT</c>. Поэтому «обновить» здесь означает «перечитать текущий
    /// срез и показать его фактическое <c>last_loaded_at</c>». Никакого
    /// ожидания свежести нет — что лежит в витрине, то и показываем.
    /// </summary>
    public sealed class MiasTimerEtlTrigger : IMartEtlTrigger
    {
        public MartRefreshSource Source => MartRefreshSource.Mias;

        public Task<MartTriggerResult> TriggerAsync(
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            // ETL запускает сисадмин по таймеру — инициировать нечего.
            return Task.FromResult(MartTriggerResult.Ok());
        }

        public Task<bool> WaitUntilFreshAsync(
            MartTriggerResult trigger,
            DateTimeOffset? previousDataAsOf,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            // Свежесть не проверяем: срез обновляется по чужому таймеру,
            // а его фактическое время показывается пользователю.
            return Task.FromResult(true);
        }
    }
}
