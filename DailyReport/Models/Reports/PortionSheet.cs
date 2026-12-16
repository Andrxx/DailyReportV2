namespace DailyReport.Models.Reports
{
    /// <summary>
    /// Вид строки печатного порционника. Влияет только на оформление:
    /// итоговые строки «Всего…» и подытог «В т.ч. дети» выделяются светло-серым.
    /// </summary>
    public enum PortionRowKind
    {
        /// <summary>Обычная строка.</summary>
        Detail,

        /// <summary>Итоговая строка «Всего…».</summary>
        Total,

        /// <summary>Подытог «В т.ч. дети».</summary>
        ChildrenSubtotal
    }

    /// <summary>Подпись строки бланка порционника и её вид.</summary>
    public sealed record PortionRow(string Label, PortionRowKind Kind);

    /// <summary>
    /// Раскладка печатного порционника: 32 строки и 8 колонок диет.
    /// Индексы строк используются разметкой и расчётом, чтобы не искать строки по тексту.
    /// </summary>
    public static class PortionSheetLayout
    {
        /// <summary>Колонок диет на бланке (без «Кол-во больных» и подписи строки).</summary>
        public const int DietColumnCount = 8;

        // --- индексы колонок диет (порядок — как в PatientDietCatalog.PortionSheetDietColumns) ---
        public const int DietOvd = 0;

        public const int DietVbd9 = 1;
        public const int DietVbd9Bm = 2;
        public const int DietShd = 3;
        public const int DietShdBm = 4;
        public const int DietAge0To6 = 5;
        public const int DietAge6To12 = 6;
        public const int DietAge6To12Bm = 7;

        // --- индексы строк ---
        public const int Total = 0;

        public const int OmsTotal = 1;
        public const int OmsAdults = 2;
        public const int OmsCaregivers = 3;
        public const int OmsChildren = 4;
        public const int OmsAge0To6 = 5;
        public const int OmsAge6To12 = 6;
        public const int OmsAge1To3 = 7;
        public const int OmsAge3To7 = 8;
        public const int OmsAge7To11 = 9;
        public const int OmsAge11To18 = 10;

        public const int BudgetTotal = 11;
        public const int BudgetAdults = 12;
        public const int BudgetCaregivers = 13;
        public const int BudgetChildren = 14;
        public const int BudgetAge0To6 = 15;
        public const int BudgetAge6To12 = 16;
        public const int BudgetAge1To3 = 17;
        public const int BudgetAge3To7 = 18;
        public const int BudgetAge7To11 = 19;
        public const int BudgetAge11To18 = 20;

        public const int PaidTotal = 21;
        public const int PaidAdults = 22;
        public const int PaidMilitary = 23;
        public const int PaidChildren = 24;
        public const int PaidAge0To6 = 25;
        public const int PaidAge6To12 = 26;
        public const int PaidAge1To3 = 27;
        public const int PaidAge3To7 = 28;
        public const int PaidAge7To11 = 29;
        public const int PaidAge11To18 = 30;
        public const int PaidCaregivers = 31;

        /// <summary>32 строки бланка в порядке печати.</summary>
        public static readonly IReadOnlyList<PortionRow> Rows = new[]
        {
            new PortionRow("Всего:", PortionRowKind.Total),
            new PortionRow("Всего ОМС:", PortionRowKind.Total),
            new PortionRow("В т.ч. взрослые", PortionRowKind.Detail),
            new PortionRow("Ухаживающие", PortionRowKind.Detail),
            new PortionRow("В т.ч. дети:", PortionRowKind.ChildrenSubtotal),
            new PortionRow("Дети 0-6 мес", PortionRowKind.Detail),
            new PortionRow("Дети 6-12 мес", PortionRowKind.Detail),
            new PortionRow("Дети 1-3 лет", PortionRowKind.Detail),
            new PortionRow("Дети 3-7 лет", PortionRowKind.Detail),
            new PortionRow("Дети 7-11 лет", PortionRowKind.Detail),
            new PortionRow("Дети 11-18 лет", PortionRowKind.Detail),
            new PortionRow("Всего бюджет:", PortionRowKind.Total),
            new PortionRow("В т.ч. взрослые", PortionRowKind.Detail),
            new PortionRow("Ухаживающие", PortionRowKind.Detail),
            new PortionRow("В т.ч. дети:", PortionRowKind.ChildrenSubtotal),
            new PortionRow("Дети 0-6 мес", PortionRowKind.Detail),
            new PortionRow("Дети 6-12 мес", PortionRowKind.Detail),
            new PortionRow("Дети 1-3 лет", PortionRowKind.Detail),
            new PortionRow("Дети 3-7 лет", PortionRowKind.Detail),
            new PortionRow("Дети 7-11 лет", PortionRowKind.Detail),
            new PortionRow("Дети 11-18 лет", PortionRowKind.Detail),
            new PortionRow("Всего платно:", PortionRowKind.Total),
            new PortionRow("В т.ч. взрослые", PortionRowKind.Detail),
            new PortionRow("В т.ч. военные", PortionRowKind.Detail),
            new PortionRow("В т.ч. дети:", PortionRowKind.ChildrenSubtotal),
            new PortionRow("Дети 0-6 мес", PortionRowKind.Detail),
            new PortionRow("Дети 6-12 мес", PortionRowKind.Detail),
            new PortionRow("Дети 1-3 лет", PortionRowKind.Detail),
            new PortionRow("Дети 3-7 лет", PortionRowKind.Detail),
            new PortionRow("Дети 7-11 лет", PortionRowKind.Detail),
            new PortionRow("Дети 11-18 лет", PortionRowKind.Detail),
            new PortionRow("В т.ч. ухаживающие", PortionRowKind.Detail)
        };
    }

    /// <summary>Строка расшифровки зондового питания: диета и количество пациентов.</summary>
    public sealed class PortionProbeDietCount
    {
        public string Label { get; set; } = string.Empty;

        public int Count { get; set; }
    }

    /// <summary>
    /// Посчитанные значения бланка: <see cref="DietCounts"/> — 32 строки × 8 диет,
    /// <see cref="PatientCounts"/> — колонка «Кол-во больных» по строкам.
    /// Ноль печатается пустой ячейкой, как на бумажном бланке.
    /// <see cref="ProbeDiets"/> — расшифровка зондового питания по диетам
    /// (пациенты со статусом <c>probe_feeding</c>).
    /// </summary>
    public sealed class PortionSheetData
    {
        public PortionSheetData()
        {
            DietCounts = new int[PortionSheetLayout.Rows.Count, PortionSheetLayout.DietColumnCount];
            PatientCounts = new int[PortionSheetLayout.Rows.Count];
        }

        public int[,] DietCounts { get; }

        public int[] PatientCounts { get; }

        /// <summary>Расшифровка зондового питания в порядке диет бланка.</summary>
        public List<PortionProbeDietCount> ProbeDiets { get; } = new();

        /// <summary>Значение в ячейке диеты; ноль — пустая ячейка на бланке.</summary>
        public int Diet(int row, int column) => DietCounts[row, column];

        /// <summary>Значение в колонке «Кол-во больных»; ноль — пустая ячейка.</summary>
        public int Count(int row) => PatientCounts[row];
    }
}
