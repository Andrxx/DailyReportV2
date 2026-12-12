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
        public int LayoutVersion { get; set; } = 2;

        /// <summary>Учётные сутки, за которые сформирован документ.</summary>
        public DateOnly ReportDate { get; set; }

        /// <summary>Дата, которая печатается в шапке (следующий день после учётных суток).</summary>
        public DateOnly DocumentDate { get; set; }

        /// <summary>Ответственная медсестра на момент формирования снимка.</summary>
        public string DutyNurse { get; set; } = string.Empty;

        public IReadOnlyList<string> DietColumns { get; set; } = Array.Empty<string>();

        public IReadOnlyList<PortionSnapshotRow> Rows { get; set; } = Array.Empty<PortionSnapshotRow>();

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
                ReportDate = reportDate,
                DocumentDate = documentDate,
                DutyNurse = dutyNurse,
                DietColumns = PatientDietCatalog.PortionSheetDietColumns,
                Rows = rows
            };
        }

        /// <summary>
        /// Разворачивает снимок в значения бланка. <c>null</c> — снимок не совпадает
        /// с текущей раскладкой (повреждён или сделан другой версией формы).
        /// </summary>
        public PortionSheetData? ToData()
        {
            if (Rows.Count != PortionSheetLayout.Rows.Count)
            {
                return null;
            }

            var columnCount = Rows[0].Diets.Count;
            var expected = PortionSheetLayout.DietColumnCount;

            // Версия 1 — старый бланк с 9 колонками (последняя «зонд»). Читаем
            // первые 8 колонок: колонка «зонд» из формы убрана.
            var legacy = LayoutVersion == 1 && columnCount == 9;

            if (!legacy && columnCount != expected)
            {
                return null;
            }

            var data = new PortionSheetData();

            for (var row = 0; row < Rows.Count; row++)
            {
                var snapshotRow = Rows[row];

                if (snapshotRow.Diets.Count != columnCount)
                {
                    return null;
                }

                data.PatientCounts[row] = snapshotRow.Count;

                for (var column = 0; column < expected; column++)
                {
                    data.DietCounts[row, column] = snapshotRow.Diets[column];
                }
            }

            return data;
        }
    }

    /// <summary>Строка снимка порционника: подпись, «Кол-во больных» и 9 диет.</summary>
    public sealed class PortionSnapshotRow
    {
        public string Label { get; set; } = string.Empty;

        public int Count { get; set; }

        public IReadOnlyList<int> Diets { get; set; } = Array.Empty<int>();
    }
}
