namespace DailyReport.Services.Reporting
{
    /// <summary>
    /// Настройки отчётных суток пожарной сводки (секция FireReporting в appsettings.json).
    /// Граница у пожарной сводки своя и совпадает с режимом работы больницы — 06:00
    /// (сутки идут с 06:00 до 06:00 следующего дня).
    /// </summary>
    public class FireReportingOptions
    {
        /// <summary>
        /// Граница, начиная с которой открываются новые отчётные сутки пожарной сводки.
        /// Значение по умолчанию — 06:00: сутки больницы идут с 06:00 до 06:00.
        /// </summary>
        public string DayCutoff { get; set; } = "06:00";
    }
}
