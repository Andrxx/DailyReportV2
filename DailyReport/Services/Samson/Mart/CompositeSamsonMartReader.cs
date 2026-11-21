namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// СКЛЕЙКА двух моков витрины в ОДИН срез.
    ///
    /// Зачем: <see cref="MockSamsonMartReader"/> описывает ПОЛНЫЙ срез со статусами
    /// (наши отделения 1–3), а <see cref="MockActiveMovementMartReader"/> — реальную
    /// таблицу <c>fact_active_movement</c> (движения суток без тех, кто состоял
    /// до его начала; наши отделения 4–6). Держать их как две разные реализации
    /// <see cref="ISamsonMartReader"/> нельзя: импорт читает ОДИН срез целиком,
    /// а <c>ValidateSlice</c> отвергает срез, в котором «смешаны два среза»
    /// (разные <c>SnapshotAt</c>).
    ///
    /// Здесь строки второй группы получают <c>SnapshotAt</c> ПЕРВОГО мока:
    /// с точки зрения остального кода это одна пачка, пришедшая в одно время.
    /// Такой композит нужен только для моков: боевой транспорт читает одну витрину
    /// и склейка ему не нужна.
    /// </summary>
    public sealed class CompositeSamsonMartReader : ISamsonMartReader
    {
        private readonly MockSamsonMartReader _fullSlice;
        private readonly MockActiveMovementMartReader _activeMovement;

        public CompositeSamsonMartReader(
            MockSamsonMartReader fullSlice,
            MockActiveMovementMartReader activeMovement)
        {
            _fullSlice = fullSlice;
            _activeMovement = activeMovement;
        }

        public async Task<SamsonMartReadResult> ReadAsync(
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            var baseRead = await _fullSlice.ReadAsync(reportDate, cancellationToken);

            // Отказ первого источника — это отказ всей витрины (флаг MockFailure
            // должен ломать оба мока одинаково: боевая витрина одна).
            if (!baseRead.Success || baseRead.Slice is null)
            {
                return baseRead.Success
                    ? SamsonMartReadResult.Failed("Витрина «Самсона» недоступна.")
                    : baseRead;
            }

            var slice = baseRead.Slice;

            var rows = new List<SamsonMartRow>(slice.Rows);
            rows.AddRange(MockActiveMovementMartReader.BuildRows(reportDate, slice.SnapshotAt));

            return SamsonMartReadResult.Ok(new SamsonMartSlice
            {
                SnapshotAt = slice.SnapshotAt,
                SchemaVersion = slice.SchemaVersion,
                Rows = rows
            });
        }
    }
}
