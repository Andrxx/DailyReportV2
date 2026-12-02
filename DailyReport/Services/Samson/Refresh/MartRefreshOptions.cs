namespace DailyReport.Services.Samson.Refresh
{
    /// <summary>
    /// Настройки глобального gate обновления витрины: секция <c>MartRefresh</c>
    /// в <c>appsettings.json</c>. На сервере переопределяется переменными окружения
    /// (<c>MartRefresh__CooldownSeconds</c> и т.д.).
    ///
    /// Строка подключения к витрине сюда НЕ входит: она задаётся только через
    /// переменные окружения и в конфиге не хранится.
    /// </summary>
    public sealed class MartRefreshOptions
    {
        /// <summary>
        /// Источник, который обновляется по запросу. <c>Summary</c> — витрина сводки
        /// (<c>mart_patient_slice</c>, источник истины для палат и сводки), <c>Mias</c> —
        /// витрина МИАС, которую наполняет ETL по таймеру (перечитываем текущий срез).
        /// </summary>
        public MartRefreshSource Source { get; set; } = MartRefreshSource.Summary;

        /// <summary>
        /// Минимальный интервал между обращениями к витрине, секунды. Ограничение
        /// глобальное: одно на всех пользователей, страницы и клиентов.
        /// </summary>
        public int CooldownSeconds { get; set; } = 30;

        /// <summary>Сколько ждать готовности нового среза после запуска ETL, секунды.</summary>
        public int EtlTimeoutSeconds { get; set; } = 15;

        /// <summary>Период опроса готовности среза, миллисекунды (зарезервировано).</summary>
        public int EtlPollIntervalMs { get; set; } = 500;

        /// <summary>
        /// Запускать обновление при первой загрузке страницы. Данные показываются
        /// сразу из нашей SQLite, обновление идёт фоном через общий gate.
        /// </summary>
        public bool AutoRefreshOnLoad { get; set; } = true;

        public int EffectiveCooldownSeconds => CooldownSeconds > 0 ? CooldownSeconds : 30;
    }
}
