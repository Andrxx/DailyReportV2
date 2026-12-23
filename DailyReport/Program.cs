using DailyReport.Components;
using DailyReport.Models;
using DailyReport.Models.Reports;
using DailyReport.Models.Security;
using DailyReport.Models.WardsModels;
using DailyReport.Services.Database;
using DailyReport.Services.Documents;
using DailyReport.Services.Kpp;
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
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddRazorPages();

builder.Services.AddAuthentication(AuthCookieHelper.Scheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "DailyReport.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/access-denied";
        options.ExpireTimeSpan = AuthCookieHelper.SessionLifetime;
        options.SlidingExpiration = false;
        options.Events = new CookieAuthenticationEvents
        {
            OnRedirectToLogin = context =>
            {
                if (context.Request.Path.StartsWithSegments("/api/kpp"))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                }

                context.Response.Redirect(context.RedirectUri);
                return Task.CompletedTask;
            },
            OnRedirectToAccessDenied = context =>
            {
                if (context.Request.Path.StartsWithSegments("/api/kpp"))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                }

                context.Response.Redirect(context.RedirectUri);
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(KppAuthPolicy.Name, policy => policy
        .RequireRole(nameof(UserRole.Admin), nameof(UserRole.Guard)));
});
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddDbContext<ApplicationContext>((services, options) => options
    .UseSqlite(builder.Configuration.GetConnectionString("localDb"))
    .AddInterceptors(services.GetRequiredService<KppSaveChangesInterceptor>()));

builder.Services.AddScoped<DepReportService>();
builder.Services.AddScoped<AutoFillService>();
builder.Services.AddScoped<SummaryService>();
builder.Services.AddScoped<AdmissionStatsService>();
builder.Services.AddScoped<FireReportService>();
builder.Services.AddScoped<DutyNurseService>();
builder.Services.AddScoped<PortionDocumentService>();
builder.Services.AddHostedService<PortionSnapshotBackgroundService>();
builder.Services.AddScoped<KppVisitSheetService>();
builder.Services.AddSingleton<KppChangeSignal>();
builder.Services.AddSingleton<KppSaveChangesInterceptor>();
builder.Services.AddSingleton<KppSnapshotHub>();
builder.Services.AddHostedService<KppSnapshotRefreshWorker>();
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

// пароли и права доступа: секция "Security" конфигурации, переопределяется переменными окружения.
// Учётные записи и роли — локальная авторизация; PasswordAccessControl пока обслуживает
// пароль редактирования порционника (PastReports заменён ролью Admin/Operator).
builder.Services.Configure<SecurityOptions>(builder.Configuration.GetSection("Security"));
builder.Services.AddScoped<IAccessControl, PasswordAccessControl>();
builder.Services.AddScoped<PortionEditSession>();
builder.Services.AddScoped<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
builder.Services.AddScoped<UserAccountService>();
builder.Services.AddScoped<CurrentUserService>();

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

// Миграции при старте: применяем только неприменённые, перед этим делаем backup SQLite.
// При ошибке миграции приложение не стартует (fail-fast).
using (var migrationScope = app.Services.CreateScope())
{
    var migrationContext = migrationScope.ServiceProvider.GetRequiredService<ApplicationContext>();
    DatabaseMigrationBootstrapper.ApplyPendingMigrations(migrationContext, app.Logger);
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// PWA КПП: /kpp без завершающего слеша ведёт на /kpp/, чтобы совпадал scope
// Service Worker и корень статики.
app.Use(async (context, next) =>
{
    if (string.Equals(context.Request.Path.Value, "/kpp", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Redirect("/kpp/");
        return;
    }

    await next();
});

// Статика: для PWA КПП (/kpp/) отдаём index.html по умолчанию и корректный
// MIME у manifest.webmanifest; сам sw.js не кешируем, чтобы обновления оболочки
// подхватывались браузером.
var staticContentTypes = new FileExtensionContentTypeProvider();
staticContentTypes.Mappings[".webmanifest"] = "application/manifest+json";

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = staticContentTypes,
    OnPrepareResponse = context =>
    {
        var path = context.Context.Request.Path.Value ?? string.Empty;
        if (path.EndsWith("/kpp/sw.js", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/kpp/index.html", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/kpp/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/kpp", StringComparison.OrdinalIgnoreCase))
        {
            context.Context.Response.Headers.CacheControl = "no-cache";
        }
    }
});
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapRazorPages();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapGet("/logout", async (HttpContext httpContext) =>
{
    await httpContext.SignOutAsync(AuthCookieHelper.Scheme);
    return Results.Redirect("/");
}).WithName("Logout");

// Установка PWA КПП: /kpp/ отдаёт StaticFiles/index.html (через UseDefaultFiles),
// /kpp без слеша — редирект на /kpp/ (см. middleware ниже).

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

// КПП: текущий снимок «Листа посещений» (только чтение, только поля документа).
// Снимок собирается из нашей БД; история не хранится. Будущие SSE-события и
// подписчики добавляются поверх этого же контракта.
var kpp = app.MapGroup("/api/kpp");

// Вход и выход пользователя охраны/администратора для модуля КПП. Пароль проверяется
// на основном сервере, cookie долгоживущая; модуль дополнительно хранит локальный
// верификатор для входа без связи (см. wwwroot/kpp/app.js).
kpp.MapPost("/auth/login", async (
    KppLoginRequest request,
    HttpContext httpContext,
    UserAccountService accounts) =>
{
    if (string.IsNullOrWhiteSpace(request.Login) || string.IsNullOrEmpty(request.Password))
    {
        return Results.Json(new { error = "Введите логин и пароль." }, statusCode: StatusCodes.Status400BadRequest);
    }

    var account = accounts.Authenticate(request.Login, request.Password);
    if (account is null)
    {
        return Results.Json(new { error = "Неверный логин или пароль." }, statusCode: StatusCodes.Status401Unauthorized);
    }

    if (account.Role is not (UserRole.Admin or UserRole.Guard))
    {
        return Results.Json(new { error = "Нет доступа к модулю КПП." }, statusCode: StatusCodes.Status403Forbidden);
    }

    await AuthCookieHelper.SignInAsync(httpContext, account);

    return Results.Ok(new
    {
        user = new
        {
            id = account.Id,
            login = account.Login,
            displayName = account.DisplayName,
            role = account.Role.ToString()
        }
    });
}).WithName("KppLogin");

kpp.MapPost("/auth/logout", async (HttpContext httpContext) =>
{
    await httpContext.SignOutAsync(AuthCookieHelper.Scheme);
    return Results.Ok(new { ok = true });
}).WithName("KppLogout");

kpp.MapGet("/visit-sheet", async (
    KppVisitSheetService svc,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    httpContext.Response.Headers.CacheControl = "no-store";
    var snapshot = await svc.BuildAsync(cancellationToken);
    return Results.Ok(snapshot);
}).RequireAuthorization(KppAuthPolicy.Name).WithName("GetKppVisitSheet");

kpp.MapGet("/visit-sheet/stream", (
    HttpContext httpContext,
    KppSnapshotHub hub,
    CancellationToken cancellationToken) =>
    KppSseEndpoint.StreamAsync(httpContext, hub, cancellationToken))
    .RequireAuthorization(KppAuthPolicy.Name)
    .WithName("StreamKppVisitSheet");

app.Run();