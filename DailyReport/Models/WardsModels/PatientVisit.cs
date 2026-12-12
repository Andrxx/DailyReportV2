namespace DailyReport.Models.WardsModels
{
    /// <summary>
    /// Посещения пациента. Выбирается на доске «Пациенты (Самсон)» в поле
    /// «Посещения» и печатается в «Листе посещения».
    /// </summary>
    public enum PatientVisit
    {
        /// <summary>Посещения запрещены (значение по умолчанию). В бланк не печатается.</summary>
        Forbidden = 0,

        /// <summary>Посещения разрешены.</summary>
        Allowed = 1,

        /// <summary>Смена ухаживающего.</summary>
        CaregiverChange = 2
    }

    /// <summary>Подписи вариантов посещений для селектора и печатного бланка.</summary>
    public static class PatientVisitCatalog
    {
        /// <summary>Варианты селектора в порядке показа.</summary>
        public static readonly IReadOnlyList<(PatientVisit Value, string Label)> Options = new[]
        {
            (PatientVisit.Forbidden, "Посещения запрещены"),
            (PatientVisit.Allowed, "Посещения разрешены"),
            (PatientVisit.CaregiverChange, "Смена ухаживающего")
        };

        /// <summary>Подпись варианта для интерфейса.</summary>
        public static string Label(PatientVisit visit) => visit switch
        {
            PatientVisit.Allowed => "Посещения разрешены",
            PatientVisit.CaregiverChange => "Смена ухаживающего",
            _ => "Посещения запрещены"
        };

        /// <summary>
        /// Текст в «Листе посещения». Для запрета (по умолчанию) ячейка остаётся
        /// пустой — в бланке ничего не печатается.
        /// </summary>
        public static string SheetText(PatientVisit visit) => visit switch
        {
            PatientVisit.Allowed => "разрешены",
            PatientVisit.CaregiverChange => "смена ухаживающего",
            _ => string.Empty
        };

        /// <summary>Разбор значения селектора; неизвестное значение — запрет.</summary>
        public static PatientVisit Parse(string? value)
            => Enum.TryParse<PatientVisit>(value, out var parsed) && Enum.IsDefined(parsed)
                ? parsed
                : PatientVisit.Forbidden;
    }
}
