namespace DailyReport.Models.Reports
{
    /// <summary>
    /// Результат ручного сохранения снимка порционника: создан новый документ
    /// или обновлён существующий, и когда снимок был отредактирован.
    /// </summary>
    public sealed class PortionSnapshotSaveResult
    {
        public bool Success { get; init; }

        /// <summary><c>true</c> — снимка не было и документ создан вручную.</summary>
        public bool Created { get; init; }

        /// <summary>Момент ручной правки, записанный в <c>EditedAt</c>.</summary>
        public DateTime? EditedAt { get; init; }

        public string? Error { get; init; }

        public static PortionSnapshotSaveResult Ok(bool created, DateTime editedAt) => new()
        {
            Success = true,
            Created = created,
            EditedAt = editedAt
        };

        public static PortionSnapshotSaveResult Fail(string error) => new()
        {
            Success = false,
            Error = error
        };
    }
}
