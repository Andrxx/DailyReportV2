namespace DailyReport.Services.Kpp;

/// <summary>Сводные количества людей: всего, пациентов и ухаживающих.</summary>
public sealed class KppVisitSheetCounts
{
    /// <summary>Всего человек = пациенты + ухаживающие.</summary>
    public int TotalPeople { get; init; }

    /// <summary>Количество фактических пациентов (пустые места палат не считаются).</summary>
    public int PatientCount { get; init; }

    /// <summary>Количество ухаживающих (уникальных людей).</summary>
    public int CaregiverCount { get; init; }
}

/// <summary>
/// Снимок «Листа посещений» для КПП. Набор полей фиксированный: только поля
/// документа «Листа посещения больных» (бокс/палата, койка, ФИО, возраст,
/// транспортабельность, посещение, выход за территорию), ухаживающие с
/// привязкой к палате и сводные количества. Медицинские данные сюда не входят.
/// Хранится клиентом только последний снимок; история не ведётся.
/// </summary>
public sealed class KppVisitSheetSnapshot
{
    /// <summary>
    /// Версия содержимого снимка (хэш зафиксированных данных). Не меняется,
    /// пока данные «Листа посещений» не изменились; используется для сравнения
    /// версий и будущих событий обновления.
    /// </summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>Момент формирования снимка по часовому поясу отчётных суток.</summary>
    public DateTimeOffset DataAt { get; init; }

    /// <summary>Отчётные сутки «Листа посещения».</summary>
    public DateOnly ReportDate { get; init; }

    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Сводные количества по всей больнице (для шапки алфавитной формы перед
    /// общей таблицей): всего человек, пациентов, ухаживающих.
    /// </summary>
    public KppVisitSheetCounts Counts { get; init; } = new();

    /// <summary>Отделения в порядке показа.</summary>
    public IReadOnlyList<KppVisitSheetDepartment> Departments { get; init; } =
        Array.Empty<KppVisitSheetDepartment>();
}

/// <summary>Отделение в снимке КПП: палаты, ухаживающие и количества отдела.</summary>
public sealed class KppVisitSheetDepartment
{
    public int DepartmentId { get; init; }

    public string DepartmentName { get; init; } = string.Empty;

    /// <summary>Количества по отделению: всего человек, пациентов, ухаживающих.</summary>
    public KppVisitSheetCounts Counts { get; init; } = new();

    /// <summary>Палаты (боксы) отделения в порядке «Листа посещения».</summary>
    public IReadOnlyList<KppVisitSheetWard> Wards { get; init; } =
        Array.Empty<KppVisitSheetWard>();
}

/// <summary>
/// Палата (бокс) отделения: строки пациентов по койкам, пустые места и
/// ухаживающие этой палаты отдельным списком. В шапке палаты — свои количества.
/// </summary>
public sealed class KppVisitSheetWard
{
    /// <summary>Полное имя/номер палаты (без сокращения до 4 символов).</summary>
    public string Ward { get; init; } = string.Empty;

    /// <summary>Количества по палате: всего человек, пациентов, ухаживающих.</summary>
    public KppVisitSheetCounts Counts { get; init; } = new();

    /// <summary>
    /// Строки пациентов, отсортированные по койкам, затем по ФИО; в конце —
    /// пустые строки свободных мест палаты (все поля строки пустые).
    /// </summary>
    public IReadOnlyList<KppVisitSheetPatient> Patients { get; init; } =
        Array.Empty<KppVisitSheetPatient>();

    /// <summary>Ухаживающие этой палаты отдельным списком.</summary>
    public IReadOnlyList<KppVisitSheetCaregiver> Caregivers { get; init; } =
        Array.Empty<KppVisitSheetCaregiver>();
}

/// <summary>Строка пациента в снимке КПП: поля «Листа посещения».</summary>
public sealed class KppVisitSheetPatient
{
    /// <summary>Номер койки; у свободного места палаты — пусто.</summary>
    public string Bed { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Age { get; init; } = string.Empty;

    /// <summary>Транспортабельность полным словом (например, «Амбулаторный»).</summary>
    public string Transportability { get; init; } = string.Empty;

    /// <summary>Текст колонки «Посещение»: «разрешены», «смена ухаживающего» или пусто.</summary>
    public string Visit { get; init; } = string.Empty;

    /// <summary>Текст колонки «Выход за территорию»: «запрещено» или пусто.</summary>
    public string Leave { get; init; } = string.Empty;
}

/// <summary>Ухаживающий в снимке КПП: ФИО (палата задаётся родительским блоком).</summary>
public sealed class KppVisitSheetCaregiver
{
    public string Name { get; init; } = string.Empty;
}
