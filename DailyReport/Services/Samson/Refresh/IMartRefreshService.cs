namespace DailyReport.Services.Samson.Refresh
{
    /// <summary>
    /// Выполнение одного цикла обновления витрины под глобальным gate.
    ///
    /// Scoped, потому что внутри работают scoped-зависимости
    /// (<c>ISamsonMartReader</c>, <c>SamsonMartImportService</c>,
    /// <c>ApplicationContext</c>). Сам таймер и состояние живут в singleton
    /// <see cref="IMartRefreshCoordinator"/> — сюда их не переносить.
    /// </summary>
    public interface IMartRefreshService
    {
        /// <summary>
        /// Обновляет витрину, соблюдая глобальный cooldown. Возвращает состояние
        /// gate после вызова: при активном cooldown работы не выполняется, при
        /// чужой попытке вызов дожидается её результата.
        /// </summary>
        Task<MartRefreshStatus> RefreshAsync(
            DateOnly reportDate,
            CancellationToken cancellationToken = default);

        /// <summary>Текущее состояние gate (без обращения к витрине).</summary>
        MartRefreshStatus GetStatus();
    }
}
