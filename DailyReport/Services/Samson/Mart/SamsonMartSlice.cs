namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Срез витрины: строки одной пачки и время фиксации данных.
    /// Витрина хранит только текущий срез и перезаписывается целиком, поэтому
    /// один срез = одна пачка строк с одинаковым <see cref="SnapshotAt"/>.
    /// </summary>
    public sealed class SamsonMartSlice
    {
        /// <summary>Время фиксации данных. Из него берётся «Время сводки», а не время нашего чтения.</summary>
        public DateTimeOffset SnapshotAt { get; init; }

        public int SchemaVersion { get; init; } = 1;

        public IReadOnlyList<SamsonMartRow> Rows { get; init; } = Array.Empty<SamsonMartRow>();
    }

    /// <summary>
    /// Итог чтения витрины. Недоступность витрины — это не исключение, а результат
    /// с понятным сообщением: страницы и сводка при этом продолжают работать
    /// (они читают нашу SQLite, а не витрину).
    /// </summary>
    public sealed class SamsonMartReadResult
    {
        public bool Success { get; init; }

        public string? Error { get; init; }

        public SamsonMartSlice? Slice { get; init; }

        public static SamsonMartReadResult Ok(SamsonMartSlice slice)
            => new() { Success = true, Slice = slice };

        public static SamsonMartReadResult Failed(string error)
            => new() { Success = false, Error = error };
    }
}
