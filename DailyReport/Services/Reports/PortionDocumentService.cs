using System.Text.Json;
using DailyReport.Models;
using DailyReport.Models.Reports;
using DailyReport.Models.WardsModels;
using DailyReport.Services.PatientStatuses;
using DailyReport.Services.Reporting;
using Microsoft.EntityFrameworkCore;

namespace DailyReport.Services.Reports
{
    /// <summary>
    /// Снимки порционника: формирование за отчётные сутки и чтение сохранённого
    /// документа. Снимок создаётся автоматически в 05:58 за прошедшие сутки и
    /// больше не меняется; дата снимка — <see cref="DocumentSnapshot.ReportDate"/>,
    /// фактическое время сохранения — <see cref="DocumentSnapshot.CreatedAt"/>.
    /// </summary>
    public sealed class PortionDocumentService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private readonly ApplicationContext _context;
        private readonly PatientStatusCatalog _statuses;
        private readonly DepReportService _depReports;
        private readonly DutyNurseService _dutyNurses;
        private readonly ReportingCalendar _calendar;
        private readonly ILogger<PortionDocumentService> _logger;

        public PortionDocumentService(
            ApplicationContext context,
            PatientStatusCatalog statuses,
            DepReportService depReports,
            DutyNurseService dutyNurses,
            ReportingCalendar calendar,
            ILogger<PortionDocumentService> logger)
        {
            _context = context;
            _statuses = statuses;
            _depReports = depReports;
            _dutyNurses = dutyNurses;
            _calendar = calendar;
            _logger = logger;
        }

        /// <summary>
        /// Формирует снимки порционника за <paramref name="reportDate"/> по всем
        /// отделениям, где есть пациенты. Уже существующие документы не трогает
        /// (повторный запуск безопасен). Возвращает число созданных документов.
        /// </summary>
        public async Task<int> CreateForDateAsync(DateOnly reportDate, CancellationToken cancellationToken = default)
        {
            var departments = await _context.Patients
                .AsNoTracking()
                .Select(patient => patient.Department)
                .Distinct()
                .ToListAsync(cancellationToken);

            var created = 0;

            foreach (var department in departments)
            {
                var exists = await _context.Documents
                    .AsNoTracking()
                    .AnyAsync(
                        document => document.DocumentType == DocumentTypes.PortionSheet
                            && document.Department == department
                            && document.ReportDate == reportDate,
                        cancellationToken);

                if (exists)
                {
                    continue;
                }

                var patients = await _context.Patients
                    .AsNoTracking()
                    .Where(patient => patient.Department == department)
                    .ToListAsync(cancellationToken);

                if (patients.Count == 0)
                {
                    continue;
                }

                var data = PortionSheetBuilder.Build(patients, _statuses);
                var payload = PortionSnapshotPayload.FromData(
                    data,
                    reportDate,
                    reportDate.AddDays(1),
                    ResolveDutyNurse(department, reportDate));

                _context.Documents.Add(new DocumentSnapshot
                {
                    DocumentType = DocumentTypes.PortionSheet,
                    Department = department,
                    ReportDate = reportDate,
                    PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
                    CreatedAt = _calendar.LocalNow
                });

                await _context.SaveChangesAsync(cancellationToken);
                created++;
            }

            return created;
        }

        /// <summary>Сохранённый снимок за отчётные сутки или <c>null</c>, если его нет.</summary>
        public async Task<PortionSnapshotPayload?> GetAsync(
            int department,
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            var document = await _context.Documents
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.DocumentType == DocumentTypes.PortionSheet
                        && item.Department == department
                        && item.ReportDate == reportDate,
                    cancellationToken);

            if (document is null)
            {
                return null;
            }

            try
            {
                var payload = JsonSerializer.Deserialize<PortionSnapshotPayload>(
                    document.PayloadJson,
                    JsonOptions);

                if (payload is null || payload.ToData() is null)
                {
                    _logger.LogWarning(
                        "Снимок порционника за {ReportDate} (отделение {Department}) повреждён или сделан другой версией раскладки.",
                        reportDate,
                        department);
                    return null;
                }

                return payload;
            }
            catch (JsonException exception)
            {
                _logger.LogWarning(
                    exception,
                    "Не удалось прочитать снимок порционника за {ReportDate} (отделение {Department}).",
                    reportDate,
                    department);
                return null;
            }
        }

        /// <summary>
        /// Дежурная медсестра для подписи: сначала сводка отделения за отчётные
        /// сутки, затем сёстры текущих суток пожарной сводки. Как и на доске,
        /// пустое значение допустимо.
        /// </summary>
        private string ResolveDutyNurse(int department, DateOnly reportDate)
        {
            var fromReport = _depReports
                .GetByNumberNoTracking(department, reportDate)?
                .dutyNurse;

            if (!string.IsNullOrWhiteSpace(fromReport))
            {
                return fromReport.Trim();
            }

            var names = _dutyNurses
                .GetForDepartment(department)
                .Select(nurse => (nurse.name ?? string.Empty).Trim())
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            return names.Count == 0 ? string.Empty : string.Join(", ", names);
        }
    }
}
