namespace DailyReport.Services.Samson
{
    /// <summary>
    /// Итог загрузки сводки из МИС. Разделяет «прошло/не прошло» и «создана/обновлена»,
    /// чтобы страница показала понятное сообщение, а не голое исключение.
    /// </summary>
    public sealed class SamsonImportResult
    {
        public bool Success { get; init; }

        /// <summary>Строка создана (true) или обновлена (false).</summary>
        public bool Created { get; init; }

        /// <summary>Имя отделения из ответа МИС.</summary>
        public string? DepartmentName { get; init; }

        /// <summary>
        /// Идентификатор отделения в МИС (<c>source.orgStructureId</c>).
        /// Нашему <c>Department.Id</c> не равен, в БД не пишется: только для журнала и сверки.
        /// </summary>
        public int? SamsonDepartmentId { get; init; }

        /// <summary>Отчётные сутки, за которые пришла сводка.</summary>
        public DateOnly ReportDate { get; init; }

        /// <summary>
        /// Предупреждения разбора: тождество движения не сошлось, код МКБ не распознан,
        /// адаптер МИС сообщил аномалию. Данные при этом записаны.
        /// </summary>
        public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

        /// <summary>Текст причины отказа. Заполнен только при <see cref="Success"/> = false.</summary>
        public string? Error { get; init; }

        /// <summary>Готовое сообщение для экрана.</summary>
        public string Message
        {
            get
            {
                if (!Success)
                {
                    return Error ?? "Не удалось загрузить сводку из МИС.";
                }

                var message = $"Сводка отделения «{DepartmentName}» {(Created ? "создана" : "обновлена")} " +
                              $"из МИС за {ReportDate:dd.MM.yyyy}. " +
                              $"Идентификатор отделения в МИС: {SamsonDepartmentId?.ToString() ?? "—"}.";

                if (Warnings.Count == 0)
                {
                    return message;
                }

                return message + $" Предупреждений: {Warnings.Count}. " + string.Join(" ", Warnings);
            }
        }

        public static SamsonImportResult Failed(string error, IReadOnlyList<string>? warnings = null)
            => new()
            {
                Error = error,
                Warnings = warnings ?? Array.Empty<string>()
            };
    }
}
