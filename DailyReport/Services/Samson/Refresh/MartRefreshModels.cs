namespace DailyReport.Services.Samson.Refresh
{
    /// <summary>Источник данных: витрина сводки или витрина МИАС.</summary>
    public enum MartRefreshSource
    {
        Mias,
        Summary
    }

    /// <summary>Фаза одного глобального цикла обновления.</summary>
    public enum MartRefreshPhase
    {
        Idle,
        Triggering,
        WaitingEtl,
        Reading,
        Importing,
        Success,
        Failed
    }

    /// <summary>
    /// Единый immutable-снапшот состояния gate. Отдаётся всем клиентам, поэтому
    /// таймер у всех один. <see cref="RemainingSeconds"/> вычисляется на сервере
    /// в момент запроса статуса; JS только отображает значение.
    /// </summary>
    public sealed class MartRefreshStatus
    {
        public MartRefreshPhase Phase { get; init; } = MartRefreshPhase.Idle;

        public MartRefreshSource Source { get; init; } = MartRefreshSource.Summary;

        /// <summary>Граница следующего разрешённого обращения к витрине.</summary>
        public DateTimeOffset NextAllowedAtUtc { get; init; }

        public int RemainingSeconds { get; init; }

        public DateTimeOffset? LastAttemptUtc { get; init; }

        public DateTimeOffset? LastSuccessUtc { get; init; }

        /// <summary>
        /// Время фиксации данных В ВИТРИНЕ (не время импорта и не время нажатия кнопки).
        /// Для склеенного среза — время снимка полной витрины.
        /// </summary>
        public DateTimeOffset? DataAsOf { get; init; }

        /// <summary>
        /// Время фиксации по каждому НАШЕМУ отделению. Нужно, когда в одном срезе
        /// склеены две витрины с разными моментами обновления: страница показывает
        /// каждому отделению его собственное время.
        /// </summary>
        public IReadOnlyDictionary<int, DateTimeOffset> DepartmentDataAsOf { get; init; }
            = new Dictionary<int, DateTimeOffset>();

        /// <summary>Номер успешного обновления. Меняется только при успехе — по нему страницы перечитывают данные.</summary>
        public long SuccessVersion { get; init; }

        public string? Message { get; init; }

        public string? Error { get; init; }

        /// <summary>Идёт внешняя работа: кнопка обязана быть неактивна, даже если cooldown истёк.</summary>
        public bool IsBusy => Phase is MartRefreshPhase.Triggering
            or MartRefreshPhase.WaitingEtl
            or MartRefreshPhase.Reading
            or MartRefreshPhase.Importing;

        public bool IsSuccess => Phase == MartRefreshPhase.Success;

        public bool IsFailed => Phase == MartRefreshPhase.Failed;
    }

    /// <summary>
    /// Разрешение на один цикл обновления. Ровно один из флагов истинен:
    /// <see cref="IsOwner"/> — выполнять работу, <see cref="IsJoiner"/> — ждать
    /// чужую попытку, <see cref="IsThrottled"/> — cooldown ещё не истёк.
    /// </summary>
    public sealed class MartRefreshLease
    {
        public long Id { get; init; }

        public bool IsOwner { get; init; }

        public bool IsJoiner { get; init; }

        public bool IsThrottled { get; init; }

        /// <summary>Результат активной попытки — для joiner'ов.</summary>
        public Task<MartRefreshStatus>? Completion { get; init; }
    }

    /// <summary>Итог запуска ETL. <c>Accepted=false</c> — отказ, импорт не выполняется.</summary>
    public sealed class MartTriggerResult
    {
        public bool Accepted { get; init; }

        public string? RunId { get; init; }

        public DateTimeOffset? RequestedAtUtc { get; init; }

        public string? Status { get; init; }

        public string? Error { get; init; }

        public static MartTriggerResult Ok(string? runId = null) => new()
        {
            Accepted = true,
            RunId = runId,
            RequestedAtUtc = DateTimeOffset.UtcNow,
            Status = "accepted"
        };

        public static MartTriggerResult Refused(string error) => new()
        {
            Accepted = false,
            RequestedAtUtc = DateTimeOffset.UtcNow,
            Status = "refused",
            Error = error
        };
    }

    /// <summary>Подписи для экрана. Единые для всех страниц.</summary>
    public static class MartRefreshText
    {
        public static string SourceLabel(MartRefreshSource source) => source switch
        {
            MartRefreshSource.Mias => "Данные из МИАС",
            _ => "Данные из витрины сводки"
        };

        public static string PhaseLabel(MartRefreshPhase phase) => phase switch
        {
            MartRefreshPhase.Triggering => "Запуск ETL…",
            MartRefreshPhase.WaitingEtl => "Ожидание данных…",
            MartRefreshPhase.Reading => "Чтение витрины…",
            MartRefreshPhase.Importing => "Импорт…",
            MartRefreshPhase.Success => "Обновлено",
            MartRefreshPhase.Failed => "Ошибка обновления",
            _ => "Можно обновить"
        };

        /// <summary>
        /// Время фиксации для отделения: сначала собственное время витрины,
        /// затем общее время снимка. Формат — <c>dd.MM.yyyy HH:mm</c>.
        /// </summary>
        public static DateTimeOffset? DataAsOfFor(MartRefreshStatus status, int departmentId)
        {
            if (status.DepartmentDataAsOf.TryGetValue(departmentId, out var own))
            {
                return own;
            }

            return status.DataAsOf;
        }

        public static string? DataAsOfText(MartRefreshStatus status, int departmentId)
            => DataAsOfFor(status, departmentId)?.ToString("dd.MM.yyyy HH:mm");
    }
}
