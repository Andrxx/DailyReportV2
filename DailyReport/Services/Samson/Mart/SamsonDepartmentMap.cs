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
    /// Идентификаторы <c>500001…500090</c> — демонстрационные (мок), специально не равны
    /// нашим <c>Department.Id</c>: так видно, что сопоставление идёт через таблицу,
    /// а не «по совпадению номера».
    ///
    /// Два разных мока держат разные группы отделений (так их можно сравнивать):
    /// - <c>500001…500004</c> — <see cref="MockSamsonMartReader"/>, будущая витрина
    ///   <c>mart_patient_slice</c>: полный срез со статусами, палатами и диагнозами;
    /// - <c>500005…500008</c> и <c>500090</c> — <see cref="MockActiveMovementMartReader"/>,
    ///   реальная витрина <c>fact_active_movement</c> (только «кто лежит сейчас», без
    ///   закрытых движений, боксы вместо палат).
    ///
    /// В реальной витрине числового id отделения НЕТ: отделение приходит ТЕКСТОМ
    /// (<c>department_name</c> = <c>1 отделение</c>…<c>8 отделение</c>, <c>ОРИТ №1</c>).
    /// Эти имена не совпадают с нашими («Первое отделение»), поэтому к основной таблице
    /// добавляются АЛИАСЫ имён: по ним строка витрины находит наше отделение, когда
    /// числового id нет. <c>Приемно-диагностическое отделение</c> не мапится: у нас оно
    /// заведено, но пациентов не имеет и в базовой сводке не участвует — строка
    /// пропускается с предупреждением, отделение не создаётся и не переименовывается.
    ///
    /// <see cref="Entries"/> перечисляет ТОЛЬКО основную (мок) таблицу: по ней идут
    /// импорт сводки, пожарной сводки и времени фиксации. Алиасы реальной витрины в этот
    /// перечень НЕ попадают, иначе отделения считались бы дважды.
    /// </summary>
    public static class SamsonDepartmentMap
    {
        public sealed record Entry(int SamsonId, string SamsonName, int OurDepartmentId);

        private const int OritDepartmentId = 500090;

        private static readonly Entry[] Map =
        {
            new(500001, "Первое отделение", 1),
            new(500002, "Второе отделение", 2),
            new(500003, "Третье отделение", 3),
            new(500004, "Четвёртое отделение", 4),
            new(500005, "5 отделение", 5),
            new(500006, "6 отделение", 6),
            new(500007, "7 отделение", 7),
            new(500008, "8 отделение", 8),
            new(OritDepartmentId, "ОРИТ №1", 90)
        };

        /// <summary>
        /// Имена реальной витрины <c>fact_active_movement</c> (числового id у неё нет).
        /// Не входят в <see cref="Entries"/>: это только дополнительный способ узнать
        /// наше отделение по тексту <c>department_name</c>.
        /// </summary>
        private static readonly (string Name, int OurDepartmentId)[] Aliases =
        {
            ("1 отделение", 1),
            ("2 отделение", 2),
            ("3 отделение", 3),
            ("4 отделение", 4),
            ("5 отделение", 5),
            ("6 отделение", 6),
            ("7 отделение", 7),
            ("8 отделение", 8),
            ("ОРИТ №1", 90)
        };

        public static IReadOnlyList<Entry> Entries => Map;

        /// <summary>Сопоставлено ли наше отделение с витриной (есть ли вообще данные).</summary>
        public static bool Contains(int ourDepartmentId)
            => Map.Any(e => e.OurDepartmentId == ourDepartmentId);

        /// <summary>
        /// Ищет наше отделение по строке витрины: сначала по идентификатору «Самсона»,
        /// затем по имени (включая алиасы реальной витрины), единственное совпадение.
        /// Неоднозначное совпадение по имени — отказ, а не «первое попавшееся».
        /// </summary>
        public static bool TryResolve(int samsonDepartmentId, string? samsonName, out int ourDepartmentId)
        {
            var byId = Map.FirstOrDefault(e => e.SamsonId == samsonDepartmentId);
            if (byId is not null)
            {
                ourDepartmentId = byId.OurDepartmentId;
                return true;
            }

            return TryResolveByName(samsonName, out ourDepartmentId);
        }

        /// <summary>
        /// Наше отделение по имени витрины. Сравнение в памяти: <c>Trim()</c>,
        /// схлопывание повторных пробелов и <c>OrdinalIgnoreCase</c>
        /// (SQLite <c>lower()</c> кириллицу не нормализует). Совпадения собираются
        /// в набор: если имя указывает более чем на одно отделение — отказ.
        /// </summary>
        public static bool TryResolveByName(string? samsonName, out int ourDepartmentId)
        {
            ourDepartmentId = 0;

            var name = NormalizeName(samsonName);
            if (name.Length == 0)
            {
                return false;
            }

            var matches = new HashSet<int>();

            foreach (var entry in Map)
            {
                if (string.Equals(NormalizeName(entry.SamsonName), name, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(entry.OurDepartmentId);
                }
            }

            foreach (var alias in Aliases)
            {
                if (string.Equals(NormalizeName(alias.Name), name, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(alias.OurDepartmentId);
                }
            }

            if (matches.Count != 1)
            {
                return false;
            }

            ourDepartmentId = matches.First();
            return true;
        }

        /// <summary>
        /// Наше отделение для строки витрины (<c>0</c> — не сопоставлено). Единая точка
        /// для импорта: неважно, пришёл ли числовой id или только текст.
        /// </summary>
        public static int ResolveOurDepartment(int samsonDepartmentId, string? samsonName)
            => TryResolve(samsonDepartmentId, samsonName, out var ourDepartmentId)
                ? ourDepartmentId
                : 0;

        /// <summary>Идентификатор отделения в «Самсоне» по нашему <c>Department.Id</c>.</summary>
        public static bool TryGetSamsonId(int ourDepartmentId, out int samsonDepartmentId)
        {
            var entry = Map.FirstOrDefault(e => e.OurDepartmentId == ourDepartmentId);
            samsonDepartmentId = entry?.SamsonId ?? 0;
            return entry is not null;
        }

        private static string NormalizeName(string? name)
        {
            var trimmed = name?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return string.Empty;
            }

            var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return string.Join(' ', parts);
        }
    }
}
