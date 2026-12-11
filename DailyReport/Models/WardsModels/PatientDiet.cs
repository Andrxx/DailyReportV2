namespace DailyReport.Models.WardsModels
{
    /// <summary>
    /// Диета пациента — выбираемый набор из печатного порционника (форма № 1-84).
    /// Подписи дословно как на бланке. Возрастные колонки бланка
    /// («0-6мес», «6-12мес», «6-12 мес б/м») в выбор диеты НЕ входят — это не диеты,
    /// а возрастные группы (см. <see cref="PatientDietCatalog.PortionSheetDietColumns"/>).
    /// Значения явные (1–6): в SQLite колонка <c>Patients.Diet</c> остаётся
    /// <c>INTEGER NULL</c>, схема не меняется. <c>null</c> — диета не назначена.
    /// </summary>
    public enum PatientDiet
    {
        /// <summary>ОВД — общий вариант диеты.</summary>
        Ovd = 1,

        /// <summary>ВБД 9.</summary>
        Vbd9 = 2,

        /// <summary>ВБД 9 б/м — безмолочная.</summary>
        Vbd9Bm = 3,

        /// <summary>ЩД — щадящая диета.</summary>
        Shd = 4,

        /// <summary>ЩД б/м — безмолочная.</summary>
        ShdBm = 5,

        /// <summary>Зонд.</summary>
        Probe = 6
    }

    /// <summary>
    /// Справочник диет порционника: порядок выбора и подписи на бланке.
    /// Единственный источник подписей для селектов доски и прототипа «Документация»,
    /// чтобы названия не расходились с печатным бланком.
    /// </summary>
    public static class PatientDietCatalog
    {
        /// <summary>Выбираемые диеты в порядке бланка («зонд» — последняя).</summary>
        public static readonly IReadOnlyList<PatientDiet> All = new[]
        {
            PatientDiet.Ovd,
            PatientDiet.Vbd9,
            PatientDiet.Vbd9Bm,
            PatientDiet.Shd,
            PatientDiet.ShdBm,
            PatientDiet.Probe
        };

        /// <summary>Подпись возрастной колонки, которую на бланке переносят на две строки.</summary>
        public const string Age6To12BmColumn = "6-12 мес б/м";

        /// <summary>
        /// Колонки печатного бланка — 9 стандартных диет/возрастных групп.
        /// Возрастные колонки есть только на бумаге, в выборе диеты пациента их нет.
        /// </summary>
        public static readonly IReadOnlyList<string> PortionSheetDietColumns = new[]
        {
            "ОВД",
            "ВБД 9",
            "ВБД 9 б/м",
            "ЩД",
            "ЩД б/м",
            "0-6мес",
            "6-12мес",
            Age6To12BmColumn,
            "зонд"
        };

        /// <summary>Подпись диеты дословно как на бланке. <c>null</c> — пустая строка.</summary>
        public static string Label(PatientDiet? diet) => diet switch
        {
            PatientDiet.Ovd => "ОВД",
            PatientDiet.Vbd9 => "ВБД 9",
            PatientDiet.Vbd9Bm => "ВБД 9 б/м",
            PatientDiet.Shd => "ЩД",
            PatientDiet.ShdBm => "ЩД б/м",
            PatientDiet.Probe => "зонд",
            _ => string.Empty
        };

        /// <summary>
        /// Разбор значения селекта. Пустая строка — диета не назначена (<c>null</c>).
        /// Неизвестное или недопустимое значение — <c>false</c>.
        /// </summary>
        public static bool TryParse(string? value, out PatientDiet? diet)
        {
            diet = null;

            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            if (Enum.TryParse<PatientDiet>(value.Trim(), out var parsed) && Enum.IsDefined(parsed))
            {
                diet = parsed;
                return true;
            }

            return false;
        }
    }
}
