namespace DailyReport.Services.Samson
{
    /// <summary>
    /// Строка нашей сводки, в которую раскладывается код МКБ.
    /// Порядок значений соответствует порядку колонок нозологий в <c>DepReport</c>
    /// и не должен меняться без правки маппера.
    /// </summary>
    public enum SamsonNozologyRow
    {
        /// <summary>«U 07.1 Covid-19».</summary>
        U071 = 0,

        /// <summary>«U 07.2 Covid-19».</summary>
        U072 = 1,

        /// <summary>«ОРИ» — острые респираторные инфекции.</summary>
        Orvi = 2,

        /// <summary>«Грипп».</summary>
        Grippe = 3,

        /// <summary>«Пневмония».</summary>
        Pneumonia = 4,

        /// <summary>«ОКИ».</summary>
        Oki = 5,

        /// <summary>«Менингит, энцефалит, миелит».</summary>
        Meningit = 6,

        /// <summary>«Гепатит».</summary>
        Hepatit = 7,

        /// <summary>«В-20» (ВИЧ).</summary>
        Hiv = 8,

        /// <summary>«Прочие» — всё, что не попало ни в одну строку.</summary>
        Other = 9,

        /// <summary>«Сепсис».</summary>
        Sepsis = 10,

        /// <summary>«Корь».</summary>
        Measles = 11
    }

    /// <summary>
    /// Одно правило раскладки: код МКБ, у которого буква совпадает с <see cref="Letter"/>,
    /// а две первые цифры группы попадают в диапазон <see cref="FirstGroup"/>–<see cref="LastGroup"/>,
    /// относится к строке сводки <see cref="Row"/>.
    /// </summary>
    public readonly record struct SamsonMkbRule(
        char Letter,
        int FirstGroup,
        int LastGroup,
        SamsonNozologyRow Row)
    {
        /// <summary>Подходит ли нормализованный код (буква + номер группы) под правило.</summary>
        public bool Matches(char letter, int group)
            => letter == Letter && group >= FirstGroup && group <= LastGroup;
    }

    /// <summary>
    /// Раскладка сырых кодов МКБ-10 по строкам нашей сводки (§ 7.1 контракта).
    ///
    /// Коннектор присылает ВСЕ коды без свёртки (около 30 частых и до ~100 редких),
    /// поэтому раскладка — наша обязанность. Служебных кодов «Прочие»/«Итого»
    /// коннектор не присылает: «Прочие» — это результат этой раскладки.
    ///
    /// Явное перечисление того, что идёт в сводку, — <see cref="ExactCodes"/> и
    /// <see cref="FamilyRules"/>. Всё, что не совпало ни с одним правилом, схлопывается
    /// в строку «Прочие» — так сумма нозологий не теряет пациента из-за редкого кода.
    ///
    /// Чтобы добавить код в сводку, достаточно дописать строку в одну из этих таблиц:
    /// остальной код (разбор, поиск правила, «Прочие») менять не нужно.
    /// </summary>
    public static class SamsonMkbClassifier
    {
        /// <summary>
        /// Точные коды, которые нельзя выразить семейством (Covid-19 задан буквой U,
        /// которая в МКБ-10 не имеет цифровых групп).
        /// </summary>
        public static IReadOnlyList<(string Prefix, SamsonNozologyRow Row)> ExactCodes { get; } =
            new (string Prefix, SamsonNozologyRow Row)[]
            {
                ("U071", SamsonNozologyRow.U071),
                ("U072", SamsonNozologyRow.U072)
            };

        /// <summary>
        /// Семейства МКБ-10, которые идут в сводку. Таблица упорядочена по букве и группе;
        /// внутри одной буквы диапазоны не пересекаются.
        /// </summary>
        public static IReadOnlyList<SamsonMkbRule> FamilyRules { get; } =
            new SamsonMkbRule[]
            {
                // A00–A09 — ОКИ; A39 — менингит; A40–A41 — сепсис.
                new('A', 0, 9, SamsonNozologyRow.Oki),
                new('A', 39, 39, SamsonNozologyRow.Meningit),
                new('A', 40, 41, SamsonNozologyRow.Sepsis),

                // B05 — корь; B15–B19 — гепатит; B20–B24 — В-20 (ВИЧ).
                new('B', 5, 5, SamsonNozologyRow.Measles),
                new('B', 15, 19, SamsonNozologyRow.Hepatit),
                new('B', 20, 24, SamsonNozologyRow.Hiv),

                // G00–G09 — менингит, энцефалит, миелит.
                new('G', 0, 9, SamsonNozologyRow.Meningit),

                // J00–J06 и J20–J22 — ОРИ; J09–J11 — грипп; J12–J18 — пневмония.
                new('J', 0, 6, SamsonNozologyRow.Orvi),
                new('J', 9, 11, SamsonNozologyRow.Grippe),
                new('J', 12, 18, SamsonNozologyRow.Pneumonia),
                new('J', 20, 22, SamsonNozologyRow.Orvi)
            };

        /// <summary>
        /// Приводит код к виду для классификации: заглавные буквы и цифры, без точки и пробелов.
        /// <c>j18.9</c> → <c>J189</c>. Пустая строка — кода нет.
        /// Для записи кода пациента используйте <see cref="NormalizeForStorage"/>.
        /// </summary>
        public static string Normalize(string? mkb)
        {
            if (string.IsNullOrWhiteSpace(mkb))
            {
                return string.Empty;
            }

            var buffer = new char[mkb.Length];
            var length = 0;

            foreach (var symbol in mkb)
            {
                if (symbol == '.' || symbol == '-' || char.IsWhiteSpace(symbol))
                {
                    continue;
                }

                buffer[length++] = char.ToUpperInvariant(symbol);
            }

            return new string(buffer, 0, length);
        }

        /// <summary>
        /// Нормализация кода для записи в <c>Patients.MkbCode</c>: заглавные буквы,
        /// без пробелов, но с сохранением точки. <c>j18.9</c> → <c>J18.9</c>,
        /// пустая строка — кода нет. Исходный код с точкой не сворачивается в <c>J189</c>.
        /// </summary>
        public static string NormalizeForStorage(string? mkb)
        {
            if (string.IsNullOrWhiteSpace(mkb))
            {
                return string.Empty;
            }

            var buffer = new char[mkb.Length];
            var length = 0;

            foreach (var symbol in mkb)
            {
                if (char.IsWhiteSpace(symbol))
                {
                    continue;
                }

                buffer[length++] = char.ToUpperInvariant(symbol);
            }

            return new string(buffer, 0, length);
        }

        /// <summary>
        /// Похож ли код на код МКБ: латинская буква и хотя бы две цифры.
        /// Служит только для предупреждения об аномалии — раскладка от этого не зависит.
        /// </summary>
        public static bool IsWellFormed(string? mkb)
        {
            var code = Normalize(mkb);
            if (code.Length < 3 || code[0] < 'A' || code[0] > 'Z')
            {
                return false;
            }

            return char.IsDigit(code[1]) && char.IsDigit(code[2]);
        }

        /// <summary>
        /// Строка нашей сводки для кода МКБ. Нераспознанное и пустое — «Прочие»:
        /// так сумма нозологий не теряет пациента из-за одного кривого кода.
        /// </summary>
        public static SamsonNozologyRow Classify(string? mkb)
        {
            var code = Normalize(mkb);

            var exact = FindExact(code);
            if (exact is SamsonNozologyRow exactRow)
            {
                return exactRow;
            }

            var family = FindFamily(code);
            return family ?? SamsonNozologyRow.Other;
        }

        /// <summary>Поиск по таблице точных кодов.</summary>
        private static SamsonNozologyRow? FindExact(string code)
        {
            if (code.Length == 0)
            {
                return null;
            }

            foreach (var (prefix, row) in ExactCodes)
            {
                if (code.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return row;
                }
            }

            return null;
        }

        /// <summary>
        /// Поиск по таблице семейств. Код должен иметь букву и две цифры группы
        /// (третий и последующие символы на семейство не влияют).
        /// </summary>
        private static SamsonNozologyRow? FindFamily(string code)
        {
            if (code.Length < 3 || code[0] < 'A' || code[0] > 'Z'
                || !char.IsDigit(code[1]) || !char.IsDigit(code[2]))
            {
                return null;
            }

            var letter = code[0];
            var group = (code[1] - '0') * 10 + (code[2] - '0');

            foreach (var rule in FamilyRules)
            {
                if (rule.Matches(letter, group))
                {
                    return rule.Row;
                }
            }

            return null;
        }
    }
}
