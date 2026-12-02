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

        /// <summary>
        /// Источник НЕ содержит закрытых движений (выбывших, переведённых, умерших) — это
        /// срез «кто лежит сейчас» (реальная витрина <c>fact_active_movement</c>). В таком
        /// срезе «Выбыло», «Умерло» и «Переведено в» НЕИЗВЕСТНЫ, а не нулевые: агрегатор
        /// обязан вернуть по ним <c>null</c>, иначе первое же обновление затрёт ручной ввод.
        /// </summary>
        public bool ClosedMovementsMissing { get; init; }

        /// <summary>
        /// Отделения, по которым закрытых движений нет — уточнение к <see cref="ClosedMovementsMissing"/>
        /// для СКЛЕЕННОГО среза: полная витрина отдаёт выбывших/умерших, а срез
        /// «кто лежит сейчас» — нет. Флаг на весь срез здесь поставить нельзя:
        /// иначе у отделений с полными данными выбывшие тоже стали бы «неизвестны».
        /// </summary>
        public IReadOnlySet<int> DepartmentsWithoutClosedMovements { get; init; }
            = new HashSet<int>();

        /// <summary>
        /// Время фиксации данных ПО КАЖДОМУ отделению, ключ — идентификатор отделения
        /// в «Самсоне». Нужно, когда в одном срезе склеены две витрины с разными
        /// моментами обновления: страница показывает каждому отделению его собственное
        /// время. Отсутствующее отделение — берётся <see cref="SnapshotAt"/>.
        /// </summary>
        public IReadOnlyDictionary<int, DateTimeOffset> DepartmentDataAsOf { get; init; }
            = new Dictionary<int, DateTimeOffset>();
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
