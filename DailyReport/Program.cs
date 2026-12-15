using DailyReport.Components;
using DailyReport.Models;
using DailyReport.Models.Reports;
using DailyReport.Models.WardsModels;
using DailyReport.Services.Documents;
using DailyReport.Services.PatientStatuses;
using DailyReport.Services.Reports;
using DailyReport.Services.Personnel;
using DailyReport.Services.Reporting;
using DailyReport.Services.Samson;
using DailyReport.Services.Samson.Mart;
using DailyReport.Services.Samson.Refresh;
using DailyReport.Services.Security;
using DailyReport.Services.Transportability;
using DailyReport.Services.Wards;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddDbContext<ApplicationContext>(options => options.UseSqlite(
    builder.Configuration.GetConnectionString("localDb")));

builder.Services.AddScoped<DepReportService>();
builder.Services.AddScoped<AutoFillService>();
builder.Services.AddScoped<SummaryService>();
builder.Services.AddScoped<AdmissionStatsService>();
builder.Services.AddScoped<FireReportService>();
builder.Services.AddScoped<DutyNurseService>();
builder.Services.AddScoped<PortionDocumentService>();
builder.Services.AddHostedService<PortionSnapshotBackgroundService>();
builder.Services.AddScoped<PersonelService>();
builder.Services.AddScoped<DutyService>();
builder.Services.AddScoped<OutPatientService>();
builder.Services.AddScoped<WardService>();
builder.Services.AddScoped<PatientService>();

// Справочник статусов пациента: коды, подписи и эффект в порционнике живут
// в appsettings.json (секция PatientStatuses). Добавление статуса не требует
// правки модели и миграции; в БД у пациента хранится JSON-массив кодов.
var patientStatuses = builder.Configuration
    .GetSection("PatientStatuses")
    .Get<List<PatientStatusDefinition>>();
builder.Services.AddSingleton(sp => new PatientStatusCatalog(
    patientStatuses,
    sp.GetRequiredService<ILogger<PatientStatusCatalog>>()));

// Справочник транспортабельности: коды и подписи живут в appsettings.json
// (секция Transportability). В Patients хранится строковый код, поэтому
// добавление значения не требует миграции.
var transportability = builder.Configuration
    .GetSection("Transportability")
    .Get<TransportabilityOptions>();
builder.Services.AddSingleton(sp => new TransportabilityCatalog(
    transportability,
    sp.GetRequiredService<ILogger<TransportabilityCatalog>>()));

// раздел «Документация»: печатные формы отделений (первый документ — порционник)
builder.Services.AddScoped<MenuDocumentService>();

// пароли и права доступа: секция "Security" конфигурации, переопределяется переменными окружения
builder.Services.Configure<SecurityOptions>(builder.Configuration.GetSection("Security"));
builder.Services.AddScoped<IAccessControl, PasswordAccessControl>();
builder.Services.AddScoped<PortionEditSession>();

// отчётные сутки: секция "Reporting" конфигурации, переопределяется переменными окружения
builder.Services.Configure<ReportingOptions>(builder.Configuration.GetSection("Reporting"));
builder.Services.AddSingleton<ReportingCalendar>();

// отчётные сутки пожарной сводки: своя граница 06:00, секция "FireReporting"
builder.Services.Configure<FireReportingOptions>(builder.Configuration.GetSection("FireReporting"));
builder.Services.AddSingleton<FireReportingCalendar>();

// импорт сводки из МИС «Самсон»: секция "Samson" (адрес коннектора в коде не прописывается).
// Пока транспорт — мок в процессе; при появлении Python-коннектора регистрация сменится
// на AddHttpClient<ISamsonConnector, SamsonConnectorClient>(), сервис-загрузчик не меняется.
builder.Services.Configure<SamsonOptions>(builder.Configuration.GetSection("Samson"));
builder.Services.AddScoped<ISamsonConnector, MockSamsonConnector>();
// разбор контрактного ответа МИС: проверки, раскладка МКБ по строкам, null-семантика
builder.Services.AddScoped<SamsonReportMapper>();
builder.Services.AddScoped<SamsonImportService>();

// витрина МИАС (транспорт 14.11.2026): читаем PostgreSQL-витрину, а не HTTP-АПИ.
// Транспорт выбирается флагом Samson:Transport:
// - Mock (по умолчанию) — два мока, склеенных в один срез: полный срез на отделения
//   1–4 (MockSamsonMartReader) и реальная таблица active movement на отделения 5–8
//   и ОРИТ (MockActiveMovementMartReader);
// - Postgres — БОЕВАЯ витрина МИАС public.fact_active_movement через ADO.NET (Npgsql),
//   класс SamsonMartConnector. Читается ТОЛЬКО раздел «Пациенты (Самсон)»: сводка
//   и пожарная сводка продолжают работать через ISamsonConnector (мок).
// Остальные слои (агрегатор, маппер, импорт, кнопки) от транспорта не зависят:
// на сервере достаточно задать Samson__Transport=Postgres и Samson__ConnectionString.
var samsonTransport = builder.Configuration["Samson:Transport"];

if (string.Equals(samsonTransport, "Postgres", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddScoped<ISamsonMartReader, SamsonMartConnector>();
}
else
{
    builder.Services.AddScoped<MockSamsonMartReader>();
    builder.Services.AddScoped<MockActiveMovementMartReader>();
    builder.Services.AddScoped<ISamsonMartReader, CompositeSamsonMartReader>();
}

builder.Services.AddScoped<SamsonMartAggregator>();

// ошибки сопоставления пациентов последнего импорта — на процесс, не на контур:
// их пишет фоновое обновление витрины, а читает доска отделения (возможно, другая сессия).
builder.Services.AddSingleton<SamsonPatientErrorStore>();

builder.Services.AddScoped<SamsonMartImportService>();

// обновление витрины по запросу: глобальный gate (один на процесс) не даёт
// обращаться к витрине чаще одного раза в CooldownSeconds. Секция "MartRefresh",
// переопределяется переменными окружения MartRefresh__CooldownSeconds и т.д.
builder.Services.Configure<MartRefreshOptions>(builder.Configuration.GetSection("MartRefresh"));
builder.Services.AddSingleton<IMartRefreshCoordinator, MartRefreshCoordinator>();
builder.Services.AddScoped<IMartEtlTrigger, MiasTimerEtlTrigger>();
builder.Services.AddScoped<IMartEtlTrigger, SummaryEtlTrigger>();
builder.Services.AddScoped<IMartRefreshService, MartRefreshService>();

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

var reports = app.MapGroup("/api/reports");

reports.MapGet("/{depNumber}", (DepReportService svc, ReportingCalendar cal, int depNumber, DateOnly? reportDate) =>
{
    var day = reportDate ?? cal.Today;
    return svc.GetByNumber(depNumber, day) is { } rep
        ? Results.Ok(rep)
        : Results.NotFound($"Отчёт для отделения {depNumber} за сутки {day:dd.MM.yyyy} не найден");
}).WithName("GetDepReport");

reports.MapPost("/", (DepReportService svc, DepReport report) =>
{
    svc.AddOrUpdate(report);
    return Results.Ok(report);
}).WithName("SaveDepReport");

app.Run();