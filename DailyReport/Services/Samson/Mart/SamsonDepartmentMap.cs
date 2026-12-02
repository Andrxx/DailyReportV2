namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Захардкоженная таблица соответствия «отделение «Самсона» → наше отделение».
    ///
    /// Почему так: наш справочник отделений — ведущий, синхронизация отделений
    /// не реализуется (слишком много неизвестных), а устойчивого внешнего ключа
    /// у МИС пока нет. Поэтому соответствие задаётся кодом и НЕ меняет
    /// <c>Departments</c>/<c>DepartmentSettings</c>: витрина не создаёт, не переименовывает
    /// и не удаляет отделения у нас.
    ///
    /// Идентификаторы <c>500001…500008</c> — демонстрационные (мок), специально не равны
    /// нашим <c>Department.Id</c>: так видно, что сопоставление идёт через таблицу,
    /// а не «по совпадению номера».
    ///
    /// Два разных мока держат разные группы отделений (так их можно сравнивать):
    /// - <c>500001…500004</c> — <see cref="MockSamsonMartReader"/>, будущая витрина
    ///   <c>mart_patient_slice</c>: полный срез со статусами, палатами и диагнозами;
    /// - <c>500005…500008</c> — <see cref="MockActiveMovementMartReader"/>, реальная
    ///   витрина <c>fact_active_movement</c> (только «кто лежит сейчас», без закрытых
    ///   движений, без палат).
    ///
    /// Имена витрины у второй группы короткие («5 отделение»), они НЕ совпадают
    /// с нашими («Пятое отделение»): сопоставление идёт по <c>samsonId</c>,
    /// а имя в нашу БД не пишется никогда.
    /// </summary>
    public static class SamsonDepartmentMap
    {
        public sealed record Entry(int SamsonId, string SamsonName, int OurDepartmentId);

        private static readonly Entry[] Map =
        {
            new(500001, "Первое отделение", 1),
            new(500002, "Второе отделение", 2),
            new(500003, "Третье отделение", 3),
            new(500004, "Четвёртое отделение", 4),
            new(500005, "5 отделение", 5),
            new(500006, "6 отделение", 6),
            new(500007, "7 отделение", 7),
            new(500008, "8 отделение", 8)
        };

        public static IReadOnlyList<Entry> Entries => Map;

        /// <summary>Сопоставлено ли наше отделение с витриной (есть ли вообще данные).</summary>
        public static bool Contains(int ourDepartmentId)
            => Map.Any(e => e.OurDepartmentId == ourDepartmentId);

        /// <summary>
        /// Ищет наше отделение по строке витрины: сначала по идентификатору «Самсона»,
        /// затем по имени (без учёта регистра, единственное совпадение).
        /// Неоднозначное совпадение по имени — отказ, а не «первое попавшееся».
        /// </summary>
        public static bool TryResolve(int samsonDepartmentId, string? samsonName, out int ourDepartmentId)
        {
            ourDepartmentId = 0;

            var byId = Map.FirstOrDefault(e => e.SamsonId == samsonDepartmentId);
            if (byId is not null)
            {
                ourDepartmentId = byId.OurDepartmentId;
                return true;
            }

            var name = samsonName?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            var byName = Map
                .Where(e => string.Equals(e.SamsonName, name, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (byName.Count != 1)
            {
                return false;
            }

            ourDepartmentId = byName[0].OurDepartmentId;
            return true;
        }

        /// <summary>Идентификатор отделения в «Самсоне» по нашему <c>Department.Id</c>.</summary>
        public static bool TryGetSamsonId(int ourDepartmentId, out int samsonDepartmentId)
        {
            var entry = Map.FirstOrDefault(e => e.OurDepartmentId == ourDepartmentId);
            samsonDepartmentId = entry?.SamsonId ?? 0;
            return entry is not null;
        }
    }
}
