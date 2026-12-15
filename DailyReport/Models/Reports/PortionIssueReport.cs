namespace DailyReport.Models.Reports
{
    /// <summary>
    /// Замечания к снимку документа: каких данных не хватало в момент его
    /// формирования. Хранится в <see cref="DocumentSnapshot.IssuesJson"/>
    /// и не пересчитывается задним числом — это аудит исходных данных.
    /// </summary>
    public sealed class PortionIssueReport
    {
        public int Version { get; set; } = 1;

        /// <summary>Проблемы по конкретным пациентам (диета, финансирование, возраст).</summary>
        public IReadOnlyList<PortionIssuePatient> Problems { get; set; } = Array.Empty<PortionIssuePatient>();

        /// <summary>
        /// Ухаживающие, которые не учтены ни по одному ребёнку в отделении.
        /// Одна запись — один ухаживающий и список его детей.
        /// </summary>
        public IReadOnlyList<PortionIssueCaregiver> Caregivers { get; set; } = Array.Empty<PortionIssueCaregiver>();

        /// <summary>Замечания к самому документу (например, устаревшая витрина).</summary>
        public IReadOnlyList<PortionIssueWarning> Warnings { get; set; } = Array.Empty<PortionIssueWarning>();
    }

    /// <summary>
    /// Пациент, у которого в момент формирования снимка не хватало данных.
    /// Правильные (заполненные) поля не сохраняются: если поле не указано
    /// в <see cref="Missing"/>, значит оно было заполнено.
    /// </summary>
    public sealed class PortionIssuePatient
    {
        public string Name { get; set; } = string.Empty;

        public int Department { get; set; }

        public string Ward { get; set; } = string.Empty;

        /// <summary>Коды отсутствующих данных, см. <see cref="PortionIssueCodes"/>.</summary>
        public IReadOnlyList<string> Missing { get; set; } = Array.Empty<string>();
    }

    /// <summary>
    /// Ухаживающий, для которого ни у одного ребёнка в отделении не отмечен
    /// патронаж, поэтому порция ухаживающего не посчитана.
    /// </summary>
    public sealed class PortionIssueCaregiver
    {
        /// <summary>ФИО ухаживающего из витрины; пусто — витрина не заполнила.</summary>
        public string CaregiverName { get; set; } = string.Empty;

        /// <summary>Дети этого ухаживающего (обычно один или два).</summary>
        public IReadOnlyList<PortionIssueChild> Children { get; set; } = Array.Empty<PortionIssueChild>();

        /// <summary>Коды отсутствующих данных; для этой проблемы — <c>patronage</c>.</summary>
        public IReadOnlyList<string> Missing { get; set; } = Array.Empty<string>();
    }

    /// <summary>Ребёнок ухаживающего в замечании снимка.</summary>
    public sealed class PortionIssueChild
    {
        public string Name { get; set; } = string.Empty;

        public int Department { get; set; }

        public string Ward { get; set; } = string.Empty;
    }

    /// <summary>Замечание к документу целиком (не к пациенту).</summary>
    public sealed class PortionIssueWarning
    {
        /// <summary>Код, например <c>mart_stale</c>.</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Готовая строка для интерфейса.</summary>
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>Коды отсутствующих данных в замечаниях снимка.</summary>
    public static class PortionIssueCodes
    {
        /// <summary>У пациента не назначена диета.</summary>
        public const string Diet = "diet";

        /// <summary>У пациента не указано финансирование.</summary>
        public const string Funding = "funding";

        /// <summary>Не удалось определить возраст для возрастной строки бланка.</summary>
        public const string Age = "age";

        /// <summary>Диета не входит в справочник бланка.</summary>
        public const string DietUnknown = "diet_unknown";

        /// <summary>Не отмечен патронаж у ухаживающего.</summary>
        public const string Patronage = "patronage";

        /// <summary>Витрина не обновлена или её данные устарели.</summary>
        public const string MartStale = "mart_stale";

        /// <summary>Документ создан вручную: автоматический снимок не формировался.</summary>
        public const string Manual = "manual";
    }

    /// <summary>
    /// Состояние снимка для интерфейса: существует ли документ, какие замечания
    /// были зафиксированы и правился ли снимок вручную.
    /// </summary>
    public sealed class PortionSnapshotStatus
    {
        public bool Exists { get; init; }

        /// <summary>
        /// <c>true</c> — список замечаний был проверен и прочитан. <c>false</c> —
        /// снимок создан до появления проверки либо JSON нечитаем.
        /// </summary>
        public bool IssueReportAvailable { get; init; }

        public IReadOnlyList<PortionIssuePatient> Problems { get; init; } = Array.Empty<PortionIssuePatient>();

        public IReadOnlyList<PortionIssueCaregiver> Caregivers { get; init; } = Array.Empty<PortionIssueCaregiver>();

        public IReadOnlyList<PortionIssueWarning> Warnings { get; init; } = Array.Empty<PortionIssueWarning>();

        public DateTime? EditedAt { get; init; }

        public bool HasIssues => Problems.Count > 0 || Caregivers.Count > 0 || Warnings.Count > 0;
    }
}
