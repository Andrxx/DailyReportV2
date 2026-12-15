using System.Text.Json;
using DailyReport.Models;
using DailyReport.Models.Reports;
using DailyReport.Models.WardsModels;
using DailyReport.Services.PatientStatuses;
using DailyReport.Services.Places;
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
        public async Task<int> CreateForDateAsync(
            DateOnly reportDate,
            IReadOnlyList<PortionIssueWarning>? warnings = null,
            CancellationToken cancellationToken = default)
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
                    // Замечания фиксируются по тем же пациентам, из которых собран
                    // бланк. Ошибка их сохранения не должна ломать снимок.
                    IssuesJson = SerializeIssues(CollectIssues(patients, warnings)),
                    CreatedAt = _calendar.LocalNow
                });

                await _context.SaveChangesAsync(cancellationToken);
                created++;
            }

            return created;
        }

        /// <summary>
        /// Ручная правка снимка порционника. Меняется только содержимое бланка
        /// (<see cref="DocumentSnapshot.PayloadJson"/>) и отметка
        /// <see cref="DocumentSnapshot.EditedAt"/>; замечания (<c>IssuesJson</c>),
        /// дата создания и ключи документа не трогаются. Если снимка за сутки нет,
        /// создаётся новый документ с замечанием <see cref="PortionIssueCodes.Manual"/>.
        /// </summary>
        public async Task<PortionSnapshotSaveResult> SaveEditedAsync(
            int department,
            DateOnly reportDate,
            PortionSheetData data,
            string? dutyNurse,
            CancellationToken cancellationToken = default)
        {
            var now = _calendar.LocalNow;

            // Ручная правка и ручное создание — только за прошедшие отчётные
            // сутки: автоматический снимок за текущие и будущие сутки ещё не
            // сформирован. Проверка дублирует ограничение формы.
            if (reportDate >= DateOnly.FromDateTime(now))
            {
                return PortionSnapshotSaveResult.Fail(
                    "Порционник можно редактировать только за прошедшие отчётные сутки (по вчерашний день включительно).");
            }
            var document = await _context.Documents
                .FirstOrDefaultAsync(
                    item => item.DocumentType == DocumentTypes.PortionSheet
                        && item.Department == department
                        && item.ReportDate == reportDate,
                    cancellationToken);

            var created = document is null;
            var nurse = (dutyNurse ?? string.Empty).Trim();

            try
            {
                if (document is null)
                {
                    var payload = PortionSnapshotPayload.FromData(
                        data,
                        reportDate,
                        reportDate.AddDays(1),
                        nurse);

                    var issues = new PortionIssueReport
                    {
                        Version = 1,
                        Warnings = new[]
                        {
                            new PortionIssueWarning
                            {
                                Code = PortionIssueCodes.Manual,
                                Message = "Документ создан вручную: автоматический снимок за эти сутки не формировался."
                            }
                        }
                    };

                    document = new DocumentSnapshot
                    {
                        DocumentType = DocumentTypes.PortionSheet,
                        Department = department,
                        ReportDate = reportDate,
                        PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
                        IssuesJson = SerializeIssues(issues),
                        CreatedAt = now,
                        EditedAt = now
                    };

                    _context.Documents.Add(document);
                }
                else
                {
                    PortionSnapshotPayload? payload = null;

                    try
                    {
                        payload = JsonSerializer.Deserialize<PortionSnapshotPayload>(
                            document.PayloadJson,
                            JsonOptions);
                    }
                    catch (JsonException exception)
                    {
                        _logger.LogWarning(
                            exception,
                            "Снимок порционника за {ReportDate} (отделение {Department}) не читается; бланк будет перезаписан при ручной правке.",
                            reportDate,
                            department);
                    }

                    payload ??= new PortionSnapshotPayload();
                    ApplyData(payload, data, reportDate, nurse);

                    // Только содержимое бланка и отметка правки. IssuesJson и
                    // CreatedAt остаются аудитом исходного формирования снимка.
                    document.PayloadJson = JsonSerializer.Serialize(payload, JsonOptions);
                    document.EditedAt = now;
                }

                await _context.SaveChangesAsync(cancellationToken);
                return PortionSnapshotSaveResult.Ok(created, now);
            }
            catch (DbUpdateException exception)
            {
                _logger.LogError(
                    exception,
                    "Не удалось сохранить ручную правку снимка порционника за {ReportDate} (отделение {Department}).",
                    reportDate,
                    department);

                return PortionSnapshotSaveResult.Fail(
                    "Не удалось сохранить снимок: возможно, он уже создан другим пользователем. Обновите страницу.");
            }
        }

        /// <summary>Переносит отредактированные значения бланка в JSON снимка.</summary>
        private static void ApplyData(
            PortionSnapshotPayload payload,
            PortionSheetData data,
            DateOnly reportDate,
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

            payload.LayoutVersion = PortionSnapshotPayload.CurrentLayoutVersion;
            payload.ReportDate = reportDate;
            if (payload.DocumentDate == default)
            {
                payload.DocumentDate = reportDate.AddDays(1);
            }

            payload.DutyNurse = dutyNurse;
            payload.DietColumns = PatientDietCatalog.PortionSheetDietColumns;
            payload.Rows = rows;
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
        /// Состояние снимка для интерфейса: есть ли документ, какие замечания были
        /// зафиксированы при его формировании и правился ли он вручную. Список
        /// замечаний не пересчитывается — это аудит исходных данных.
        /// </summary>
        public async Task<PortionSnapshotStatus> GetStatusAsync(
            int department,
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            var document = await _context.Documents
                .AsNoTracking()
                .Where(item => item.DocumentType == DocumentTypes.PortionSheet
                    && item.Department == department
                    && item.ReportDate == reportDate)
                .Select(item => new { item.IssuesJson, item.EditedAt })
                .FirstOrDefaultAsync(cancellationToken);

            if (document is null)
            {
                return new PortionSnapshotStatus { Exists = false };
            }

            var status = new PortionSnapshotStatus
            {
                Exists = true,
                EditedAt = document.EditedAt
            };

            // Замечания не проверялись (старый снимок) — блок в интерфейсе не
            // показываем, но и не считаем документ «чистым».
            if (string.IsNullOrWhiteSpace(document.IssuesJson))
            {
                return status;
            }

            try
            {
                var report = JsonSerializer.Deserialize<PortionIssueReport>(
                    document.IssuesJson,
                    JsonOptions);

                if (report is null)
                {
                    return status;
                }

                return new PortionSnapshotStatus
                {
                    Exists = true,
                    IssueReportAvailable = true,
                    EditedAt = document.EditedAt,
                    Problems = report.Problems ?? Array.Empty<PortionIssuePatient>(),
                    Caregivers = report.Caregivers ?? Array.Empty<PortionIssueCaregiver>(),
                    Warnings = report.Warnings ?? Array.Empty<PortionIssueWarning>()
                };
            }
            catch (JsonException exception)
            {
                _logger.LogWarning(
                    exception,
                    "Не удалось прочитать замечания снимка порционника за {ReportDate} (отделение {Department}).",
                    reportDate,
                    department);
                return status;
            }
        }

        /// <summary>
        /// Проверяет пациентов снимка: каких полей не хватало для раскладки бланка.
        /// Сохраняются только коды отсутствующих данных — заполненные поля не
        /// дублируются (если кода нет, значит поле было заполнено).
        /// </summary>
        private PortionIssueReport CollectIssues(
            IReadOnlyList<Patient> patients,
            IReadOnlyList<PortionIssueWarning>? warnings)
        {
            var problems = new List<PortionIssuePatient>();

            foreach (var patient in patients)
            {
                var missing = new List<string>(4);

                if (patient.Diet is null)
                {
                    missing.Add(PortionIssueCodes.Diet);
                }
                else if (!Enum.IsDefined(patient.Diet.Value))
                {
                    missing.Add(PortionIssueCodes.DietUnknown);
                }

                if (patient.FundingType is null)
                {
                    missing.Add(PortionIssueCodes.Funding);
                }

                if (!PatientAge.TryGetTotalMonths(patient, out _))
                {
                    missing.Add(PortionIssueCodes.Age);
                }

                if (missing.Count == 0)
                {
                    continue;
                }

                problems.Add(new PortionIssuePatient
                {
                    Name = (patient.Name ?? string.Empty).Trim(),
                    Department = patient.Department,
                    Ward = (patient.WardNumber ?? string.Empty).Trim(),
                    Missing = missing
                });
            }

            return new PortionIssueReport
            {
                Version = 1,
                Problems = problems,
                Caregivers = CaregiverIssueCollector.Collect(patients, _statuses),
                Warnings = warnings ?? Array.Empty<PortionIssueWarning>()
            };
        }

        /// <summary>
        /// Замечания сохраняются вместе со снимком. Если сериализация не удалась,
        /// снимок всё равно создаётся — печать важнее диагностики.
        /// </summary>
        private string? SerializeIssues(PortionIssueReport report)
        {
            try
            {
                return JsonSerializer.Serialize(report, JsonOptions);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Не удалось сохранить замечания снимка порционника.");
                return null;
            }
        }

        /// <summary>
        /// Дежурная медсестра для подписи: сначала сводка отделения за отчётные
        /// сутки, затем только первая сестра текущих суток пожарной сводки
        /// (остальные игнорируются). Как и на доске, пустое значение допустимо.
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

            return _dutyNurses.GetFirstForDepartment(department);
        }
    }
}
