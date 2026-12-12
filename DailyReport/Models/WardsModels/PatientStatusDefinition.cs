namespace DailyReport.Models.WardsModels
{
    /// <summary>
    /// Что статус делает в печатном порционнике. Значение задаётся в
    /// <c>appsettings.json</c> (секция <c>PatientStatuses</c>), чтобы добавление
    /// нового статуса, влияющего на бланк, не требовало правки кода.
    /// </summary>
    public enum PatientStatusPortion
    {
        /// <summary>На бланк не влияет.</summary>
        None = 0,

        /// <summary>
        /// Устаревший эффект (до 12.12.2026): даёт ухаживающему порцию ОВД по
        /// старому расчёту (возраст/статус + <c>HasCaregiver</c>). В актуальном
        /// расчёте не используется: питание даёт только патронаж. Оставлен как
        /// возможный фоллбэк.
        /// </summary>
        Caregiver = 1,

        /// <summary>Заполняет строку «В т.ч. военные» платного блока.</summary>
        Military = 2
    }

    /// <summary>
    /// Источник статуса. <see cref="Manual"/> — ставится вручную на доске и
    /// импортом не затрагивается. <see cref="Vitrina"/> — приходит из витрины
    /// «Самсона» и пересобирается импортом при каждом обновлении.
    /// </summary>
    public enum PatientStatusSource
    {
        Manual = 0,
        Vitrina = 1
    }

    /// <summary>
    /// Описание статуса пациента из секции <c>PatientStatuses</c> в
    /// <c>appsettings.json</c>. Код — стабильный идентификатор в БД; подпись
    /// можно менять свободно.
    /// </summary>
    public sealed class PatientStatusDefinition
    {
        /// <summary>Стабильный код в нижнем регистре (например, <c>needs_care</c>).</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Подпись в селекторе и на доске.</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>Порядок в селекторе: меньше — выше.</summary>
        public int Order { get; set; }

        /// <summary>Влияние на порционник.</summary>
        public PatientStatusPortion Portion { get; set; }

        /// <summary>Кто выставляет статус: вручную или витрина.</summary>
        public PatientStatusSource Source { get; set; } = PatientStatusSource.Manual;

        /// <summary>
        /// <c>false</c> — статус скрыт из селектора, но уже назначенные значения
        /// сохраняются и показываются на доске.
        /// </summary>
        public bool Active { get; set; } = true;
    }
}
