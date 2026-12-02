namespace DailyReport.Services.Samson.Refresh
{
    /// <summary>
    /// Единственный владелец глобального таймера обновления витрины.
    ///
    /// Singleton: таймер обязан быть один на процесс, иначе 20 клиентов дадут
    /// 20 обращений к витрине. Хранит ТОЛЬКО состояние/подписчиков и никогда —
    /// <c>ApplicationContext</c>, <c>ISamsonMartReader</c> или другие scoped-зависимости.
    ///
    /// Ограничение: состояние живёт в памяти одного процесса. При нескольких
    /// инстансах приложения таймер придётся вынести в общее хранилище (сейчас
    /// развёртывание одноинстансное).
    /// </summary>
    public interface IMartRefreshCoordinator
    {
        /// <summary>Текущий снапшот с пересчитанным остатком секунд.</summary>
        MartRefreshStatus GetStatus();

        /// <summary>
        /// Пытается получить разрешение на цикл. Внутри lock:
        /// активная попытка → joiner; cooldown активен → throttled; иначе owner.
        /// </summary>
        MartRefreshLease TryAcquire(DateTimeOffset now);

        void ReportProgress(MartRefreshLease lease, MartRefreshPhase phase, string? message = null);

        /// <summary>
        /// Фиксирует успех. <paramref name="dataAsOf"/> — время фиксации из витрины,
        /// <paramref name="departmentDataAsOf"/> — время по каждому нашему отделению.
        /// </summary>
        void ReportSuccess(
            MartRefreshLease lease,
            DateTimeOffset? dataAsOf,
            IReadOnlyDictionary<int, DateTimeOffset>? departmentDataAsOf,
            string? message = null);

        void ReportFailure(MartRefreshLease lease, string error);

        /// <summary>Снимает «занято», фиксирует финальную фазу и будит joiner'ов. Вызывать в finally.</summary>
        void Complete(MartRefreshLease lease);

        /// <summary>Состояние изменилось (для перерисовки подписанных компонентов).</summary>
        event Action? Changed;
    }
}
