using DailyReport.Models.Reports;
using DailyReport.Services.Reports;
using DailyReport.Services.Reporting;

namespace DailyReport.Services.Samson
{
    /// <summary>
    /// «Сервис-загрузчик»: сценарий импорта сводки из МИС «Самсон» в нашу БД.
    ///
    /// Границы ответственности:
    /// - транспорт (HTTP/мок) живёт в <see cref="ISamsonConnector"/> и отдаёт контрактный DTO;
    /// - разбор контракта и раскладка по полям — в <see cref="SamsonReportMapper"/>;
    /// - запись в нашу БД — в <see cref="DepReportService"/>;
    /// - здесь только сценарий: запросить → разобрать → upsert.
    ///
    /// Со временем сюда же добавятся синхронизация отделений (не реализуется до
    /// согласования модели), импорт пожарной сводки и заливка диапазона суток.
    ///
    /// Наш справочник отделений — ведущий: сервис НИКОГДА не создаёт и не переименовывает
    /// отделения, а имя из ответа используется только для сверки с переданным.
    /// </summary>
    public class SamsonImportService
    {
        private readonly ISamsonConnector _connector;
        private readonly SamsonReportMapper _mapper;
        private readonly DepReportService _reports;
        private readonly ReportingCalendar _calendar;

        public SamsonImportService(
            ISamsonConnector connector,
            SamsonReportMapper mapper,
            DepReportService reports,
            ReportingCalendar calendar)
        {
            _connector = connector;
            _mapper = mapper;
            _reports = reports;
            _calendar = calendar;
        }

        /// <summary>
        /// Загружает сводку отделения за отчётные сутки и сохраняет её в нашу БД.
        /// Существующая строка обновляется только по картируемым полям, дублей не появляется.
        ///
        /// Поля, которых в ответе нет (<c>null</c>), не меняются — ручной ввод сохраняется.
        /// При отказе разбора в БД не пишется ничего.
        /// </summary>
        public async Task<SamsonImportResult> ImportAsync(
            int departmentId,
            string? departmentName,
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            var name = departmentName?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return SamsonImportResult.Failed(
                    "Не передано имя отделения — загрузка из МИС невозможна.");
            }

            var report = await _connector.GetDepartmentReportAsync(
                departmentId, name, reportDate, cancellationToken);

            if (report is null)
            {
                return SamsonImportResult.Failed($"МИС не вернула сводку отделения «{name}».");
            }

            // Отслеживаемый экземпляр (или новый) — конвенция сервисов V2.
            var existing = _reports.GetByNumber(departmentId, reportDate);
            var target = existing ?? new DepReport
            {
                depNumber = departmentId,
                reportDate = reportDate
            };

            // Разбор заодно сверяет имя отделения, дату, версию контракта и обязательные блоки.
            // При отказе target не меняется: маппер пишет значения только после полной проверки.
            var mapping = _mapper.Apply(report, target, name, reportDate);

            if (!mapping.Success)
            {
                return SamsonImportResult.Failed(
                    mapping.Error ?? "Не удалось разобрать ответ МИС.", mapping.Warnings);
            }

            // Отчётные сутки задаёт форма/запрос и импорт их не сдвигает.
            target.depNumber = departmentId;
            target.reportDate = reportDate;
            target.date = _calendar.LocalNow;

            _reports.AddOrUpdate(target);

            return new SamsonImportResult
            {
                Success = true,
                Created = existing is null,
                DepartmentName = report.DepartmentName?.Trim(),
                SamsonDepartmentId = report.Source?.OrgStructureId,
                ReportDate = reportDate,
                Warnings = mapping.Warnings
            };
        }
    }
}
