namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Итог импорта сводки отделения из витрины «Самсона».
    /// Отдельный класс от <see cref="SamsonImportResult"/>: там сообщение говорит
    /// «из МИС» и нет времени фиксации данных, которое для витрины обязательно.
    /// </summary>
    public sealed class SamsonMartDepartmentImportResult
    {
        public bool Success { get; init; }

        public bool Created { get; init; }

        public string? DepartmentName { get; init; }

        /// <summary>Идентификатор отделения в «Самсоне» (для журнала и сверки, в БД не пишется).</summary>
        public int? SamsonDepartmentId { get; init; }

        public DateOnly ReportDate { get; init; }

        /// <summary>
        /// Время фиксации данных из витрины (<c>snapshot_at</c>), а НЕ время импорта.
        /// Показывается пользователю как «данные на …».
        /// </summary>
        public DateTimeOffset? SnapshotAt { get; init; }

        public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

        public string? Error { get; init; }

        public string Message
        {
            get
            {
                if (!Success)
                {
                    return Error ?? "Не удалось загрузить сводку из «Самсона».";
                }

                var message = $"Сводка отделения «{DepartmentName}» {(Created ? "создана" : "обновлена")} " +
                              $"по витрине «Самсона» за {ReportDate:dd.MM.yyyy}.";

                if (SnapshotAt is DateTimeOffset snapshot)
                {
                    message += $" Данные зафиксированы: {snapshot:dd.MM.yyyy HH:mm}.";
                }

                if (Warnings.Count == 0)
                {
                    return message;
                }

                return message + $" Предупреждений: {Warnings.Count}. " + string.Join(" ", Warnings);
            }
        }

        public static SamsonMartDepartmentImportResult Failed(string error, IReadOnlyList<string>? warnings = null)
            => new()
            {
                Error = error,
                Warnings = warnings ?? Array.Empty<string>()
            };
    }

    /// <summary>Итог импорта пожарной сводки: сколько подразделений создано/обновлено/пропущено.</summary>
    public sealed class SamsonFireImportResult
    {
        public bool Success { get; init; }

        public string? Error { get; init; }

        /// <summary>Пожарные отчётные сутки (граница 06:00, сутки больницы).</summary>
        public DateOnly ReportDate { get; init; }

        public DateTimeOffset? SnapshotAt { get; init; }

        /// <summary>
        /// Название подразделения, если импорт шёл по ОДНОМУ подразделению
        /// (форма <c>/firereport/{DepartmentId}</c>). При импорте по всей сводке — <c>null</c>.
        /// </summary>
        public string? DepartmentName { get; init; }

        public int Created { get; init; }

        public int Updated { get; init; }

        /// <summary>Подразделения, по которым в витрине нет строк (их ручной ввод сохранён).</summary>
        public int Skipped { get; init; }

        public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

        public string Message
        {
            get
            {
                if (!Success)
                {
                    return Error ?? "Не удалось загрузить пожарную сводку из «Самсона».";
                }

                var message = DepartmentName is null
                    ? $"Пожарная сводка за {ReportDate:dd.MM.yyyy}: " +
                      $"создано {Created}, обновлено {Updated}, пропущено {Skipped}."
                    : $"Подразделение «{DepartmentName}»: численность " +
                      $"{(Created > 0 ? "создана" : "обновлена")} по витрине «Самсона» " +
                      $"за {ReportDate:dd.MM.yyyy}.";

                if (SnapshotAt is DateTimeOffset snapshot)
                {
                    message += $" Данные зафиксированы: {snapshot:dd.MM.yyyy HH:mm}.";
                }

                if (Notes.Count > 0)
                {
                    message += " " + string.Join(" ", Notes);
                }

                return message;
            }
        }

        public static SamsonFireImportResult Failed(string error, IReadOnlyList<string>? notes = null)
            => new() { Error = error, Notes = notes ?? Array.Empty<string>() };
    }

    /// <summary>Итог импорта пациентов палат из витрины (разрез «Палаты»).</summary>
    public sealed class SamsonWardImportResult
    {
        public bool Success { get; init; }

        public string? Error { get; init; }

        public int DepartmentId { get; init; }

        public string? DepartmentName { get; init; }

        public DateTimeOffset? SnapshotAt { get; init; }

        public int Created { get; init; }

        public int Updated { get; init; }

        public int Skipped { get; init; }

        public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

        public string Message
        {
            get
            {
                if (!Success)
                {
                    return Error ?? "Не удалось загрузить пациентов из «Самсона».";
                }

                var message = $"Пациенты отделения «{DepartmentName}» по витрине «Самсона»: " +
                              $"добавлено {Created}, обновлено {Updated}, пропущено {Skipped}.";

                if (SnapshotAt is DateTimeOffset snapshot)
                {
                    message += $" Данные зафиксированы: {snapshot:dd.MM.yyyy HH:mm}.";
                }

                if (Notes.Count > 0)
                {
                    message += " " + string.Join(" ", Notes);
                }

                return message;
            }
        }

        public static SamsonWardImportResult Failed(string error, IReadOnlyList<string>? notes = null)
            => new() { Error = error, Notes = notes ?? Array.Empty<string>() };
    }
}
