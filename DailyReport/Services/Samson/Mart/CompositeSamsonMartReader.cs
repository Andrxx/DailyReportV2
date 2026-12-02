namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// СКЛЕЙКА двух моков витрины в ОДИН срез.
    ///
    /// Зачем: <see cref="MockSamsonMartReader"/> описывает ПОЛНЫЙ срез со статусами
    /// и палатами (наши отделения 1–4), а <see cref="MockActiveMovementMartReader"/> —
    /// реальную таблицу <c>fact_active_movement</c> (наши отделения 5–8). Держать их
    /// как две разные реализации <see cref="ISamsonMartReader"/> нельзя: импорт читает
    /// ОДИН срез целиком, а <c>ValidateSlice</c> отвергает срез, в котором «смешаны
    /// два среза» (разные <c>SnapshotAt</c> у строк).
    ///
    /// Поэтому:
    /// - строки второй группы получают <c>SnapshotAt</c> ПЕРВОГО мока — с точки зрения
    ///   остального кода это одна пачка;
    /// - РАЗНОЕ время обновления двух витрин не теряется: оно лежит в
    ///   <see cref="SamsonMartSlice.DepartmentDataAsOf"/> (каждому отделению своё)
    ///   и показывается пользователю как «данные на …»;
    /// - закрытых движений у МИАС нет, поэтому её отделения попадают в
    ///   <see cref="SamsonMartSlice.DepartmentsWithoutClosedMovements"/>: у отделений
    ///   1–4 выбывшие/умершие есть и остаются, у 5–8 они «неизвестны», а не нулевые.
    ///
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

            // Строки МИАС получают общее время пачки: иначе проверка среза отвергнет
            // склейку. Их собственное время обновления уходит в DepartmentDataAsOf.
            var miasRows = MockActiveMovementMartReader.BuildRows(reportDate, slice.SnapshotAt);
            var miasAsOf = MockActiveMovementMartReader.DataAsOf(slice.SnapshotAt);
            var miasDepartments = MockActiveMovementMartReader.DepartmentIds;

            var rows = new List<SamsonMartRow>(slice.Rows);
            rows.AddRange(miasRows);

            var dataAsOf = new Dictionary<int, DateTimeOffset>(slice.DepartmentDataAsOf);
            var withoutClosed = new HashSet<int>(slice.DepartmentsWithoutClosedMovements);

            foreach (var departmentId in miasDepartments)
            {
                dataAsOf[departmentId] = miasAsOf;
                withoutClosed.Add(departmentId);
            }

            return SamsonMartReadResult.Ok(new SamsonMartSlice
            {
                SnapshotAt = slice.SnapshotAt,
                SchemaVersion = slice.SchemaVersion,
                Rows = rows,
                ClosedMovementsMissing = slice.ClosedMovementsMissing,
                DepartmentsWithoutClosedMovements = withoutClosed,
                DepartmentDataAsOf = dataAsOf
            });
        }
    }
}
