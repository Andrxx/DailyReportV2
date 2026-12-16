using DailyReport.Models.Reports;
using DailyReport.Models.WardsModels;

namespace DailyReport.Services.Reports
{
    /// <summary>
    /// Содержимое снимка порционника в JSON. Хранится в
    /// <see cref="DailyReport.Models.Reports.DocumentSnapshot.PayloadJson"/>.
    ///
    /// Версия раскладки и подписи строк/колонок лежат внутри JSON, поэтому
    /// изменение бланка не требует миграции БД.
    /// </summary>
    public sealed class PortionSnapshotPayload
    {
        /// <summary>
        /// Версия раскладки: 3 — платный блок с шестью группами детей и
        /// отдельной строкой «В т.ч. военные» (32 строки); 1–2 — старый
        /// бланк из 27 строк (читается и переводится в текущую раскладку).
        /// </summary>
        public const int CurrentLayoutVersion = 3;

        public int LayoutVersion { get; set; } = CurrentLayoutVersion;

        /// <summary>Учётные сутки, за которые сформирован документ.</summary>
        public DateOnly ReportDate { get; set; }

        /// <summary>Дата, которая печатается в шапке (следующий день после учётных суток).</summary>
        public DateOnly DocumentDate { get; set; }

        /// <summary>Ответственная медсестра на момент формирования снимка.</summary>
        public string DutyNurse { get; set; } = string.Empty;

        public IReadOnlyList<string> DietColumns { get; set; } = Array.Empty<string>();

        public IReadOnlyList<PortionSnapshotRow> Rows { get; set; } = Array.Empty<PortionSnapshotRow>();

        /// <summary>Расшифровка зондового питания по диетам на момент снимка.</summary>
        public IReadOnlyList<PortionProbeDietCount> ProbeDiets { get; set; } =
            Array.Empty<PortionProbeDietCount>();

        /// <summary>Собирает снимок из посчитанного бланка.</summary>
        public static PortionSnapshotPayload FromData(
            PortionSheetData data,
            DateOnly reportDate,
            DateOnly documentDate,
            string dutyNurse)
        {
            var rows = new List<PortionSnapshotRow>(PortionSheetLayout.Rows.Count);

            for (var row = 0; row < PortionSheetLayout.Rows.Count; row++)
            {
                var diets = new int[PortionSheetLayout.DietColumnCount];
                for (var column = 0; column < diets.Length; column++)
                {
                    diets[column] = data.Diet(row, column);
                }

                rows.Add(new PortionSnapshotRow
                {
                    Label = PortionSheetLayout.Rows[row].Label,
                    Count = data.Count(row),
                    Diets = diets
                });
            }

            return new PortionSnapshotPayload
            {
                LayoutVersion = CurrentLayoutVersion,
                ReportDate = reportDate,
                DocumentDate = documentDate,
                DutyNurse = dutyNurse,
                DietColumns = PatientDietCatalog.PortionSheetDietColumns,
                Rows = rows,
                ProbeDiets = data.ProbeDiets
                    .Select(item => new PortionProbeDietCount
                    {
                        Label = item.Label,
                        Count = item.Count
                    })
                    .ToList()
            };
        }

        /// <summary>
        /// Разворачивает снимок в значения бланка. <c>null</c> — снимок не совпадает
        /// с текущей раскладкой (повреждён или сделан другой версией формы).
        /// </summary>
        public PortionSheetData? ToData()
        {
            if (Rows.Count == 0)
            {
                return null;
            }

            var columnCount = Rows[0].Diets.Count;
            var expected = PortionSheetLayout.DietColumnCount;

            // Версия 1 — старый бланк с 9 колонками (последняя «зонд»). Читаем
            // первые 8 колонок: колонка «зонд» из формы убрана.
            var legacy9 = LayoutVersion == 1 && columnCount == 9;

            if (!legacy9 && columnCount != expected)
            {
                return null;
            }

            foreach (var snapshotRow in Rows)
            {
                if (snapshotRow.Diets.Count != columnCount)
                {
                    return null;
                }
            }

            // Версии 1–2 — старый бланк из 27 строк. Переводим его в текущую
            // раскладку при чтении, чтобы исторические снимки и вчерашний снимок
            // оставались доступны без миграции БД.
            if (Rows.Count == LegacyRowCount && LayoutVersion <= 2)
            {
                return ConvertLegacy(expected);
            }

            if (Rows.Count != PortionSheetLayout.Rows.Count)
            {
                return null;
            }

            var data = new PortionSheetData();

            for (var row = 0; row < Rows.Count; row++)
            {
                var snapshotRow = Rows[row];
                data.PatientCounts[row] = snapshotRow.Count;

                for (var column = 0; column < expected; column++)
                {
                    data.DietCounts[row, column] = snapshotRow.Diets[column];
                }
            }

            foreach (var probe in ProbeDiets ?? Array.Empty<PortionProbeDietCount>())
            {
                if (string.IsNullOrWhiteSpace(probe.Label) || probe.Count <= 0)
                {
                    continue;
                }

                data.ProbeDiets.Add(new PortionProbeDietCount
                {
                    Label = probe.Label,
                    Count = probe.Count
                });
            }

            return data;
        }

        // Индексы старого бланка из 27 строк (версия 2).
        private const int LegacyRowCount = 27;

        /// <summary>
        /// Перевод старого 27-строчного снимка в текущую раскладку. Строки до
        /// платного блока совпадают по индексам. В платном блоке старый
        /// «В т.ч. взрослые» включал военнослужащих — вычитаем их в отдельную
        /// строку «В т.ч. военные»; подытог детей переносим, а недостающие
        /// возрастные строки платного блока остаются пустыми (в старом бланке
        /// из них была только «6-12 мес»).
        /// </summary>
        private PortionSheetData ConvertLegacy(int expected)
        {
            var data = new PortionSheetData();

            void CopyRow(int from, int to, bool subtractMilitary = false)
            {
                data.PatientCounts[to] = subtractMilitary
                    ? Math.Max(0, Rows[from].Count - Rows[25].Count)
                    : Rows[from].Count;

                for (var column = 0; column < expected; column++)
                {
                    data.DietCounts[to, column] = subtractMilitary
                        ? Math.Max(0, Rows[from].Diets[column] - Rows[25].Diets[column])
                        : Rows[from].Diets[column];
                }
            }

            // «Всего» и блоки ОМС/бюджет: индексы 0..20 не изменились.
            for (var row = 0; row <= 20; row++)
            {
                CopyRow(row, row);
            }

            CopyRow(21, PortionSheetLayout.PaidTotal);
            CopyRow(22, PortionSheetLayout.PaidAdults, subtractMilitary: true);
            CopyRow(25, PortionSheetLayout.PaidMilitary);
            CopyRow(23, PortionSheetLayout.PaidChildren);
            CopyRow(24, PortionSheetLayout.PaidAge6To12);
            CopyRow(26, PortionSheetLayout.PaidCaregivers);

            return data;
        }
    }

    /// <summary>Строка снимка порционника: подпись, «Кол-во больных» и диеты бланка.</summary>
    public sealed class PortionSnapshotRow
    {
        public string Label { get; set; } = string.Empty;

        public int Count { get; set; }

        public IReadOnlyList<int> Diets { get; set; } = Array.Empty<int>();
    }
}
