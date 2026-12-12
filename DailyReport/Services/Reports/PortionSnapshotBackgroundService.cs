using DailyReport.Services.Reporting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DailyReport.Services.Reports
{
    /// <summary>
    /// Автоматический снимок порционника за прошедшие учётные сутки.
    ///
    /// Запуск — по расписанию в 05:58, чтобы к 06:00 (граница учётных суток
    /// порционника) БД уже была прочитана и документы сформированы. Постоянного
    /// опроса БД раз в минуту нет: служба спит до следующего окна.
    ///
    /// Если приложение стартовало после 06:00, догоняющего снимка не делаем:
    /// пользователь увидит сообщение у кнопки «Порционник на …» и напечатает
    /// текущие данные.
    /// </summary>
    public sealed class PortionSnapshotBackgroundService : BackgroundService
    {
        /// <summary>Время запуска снимка (за 2 минуты до границы 06:00).</summary>
        public static readonly TimeOnly SnapshotTime = new(5, 58);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ReportingCalendar _calendar;
        private readonly ILogger<PortionSnapshotBackgroundService> _logger;

        public PortionSnapshotBackgroundService(
            IServiceScopeFactory scopeFactory,
            ReportingCalendar calendar,
            ILogger<PortionSnapshotBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _calendar = calendar;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var now = _calendar.LocalNow;

                // Окно 05:58 – 06:00: запускаемся сразу (в том числе если служба
                // поднялась в 05:59). После 06:00 сегодняшний снимок не делаем.
                if (IsRunWindow(now))
                {
                    await CreateForPreviousDayAsync(now, stoppingToken);
                }

                if (!await DelayUntilAsync(NextRun(now), stoppingToken))
                {
                    break;
                }
            }
        }

        /// <summary>
        /// Окно запуска: с 05:58 до границы учётных суток порционника (06:00).
        /// </summary>
        public static bool IsRunWindow(DateTime now)
        {
            var time = now.TimeOfDay;
            return time >= SnapshotTime.ToTimeSpan()
                && time < PortionSheetBuilder.DayCutoff.ToTimeSpan();
        }

        /// <summary>
        /// Следующий запуск: сегодня в 05:58, если ещё не наступило, иначе завтра.
        /// </summary>
        public static DateTime NextRun(DateTime now)
        {
            var today = now.Date + SnapshotTime.ToTimeSpan();
            return now < today ? today : today.AddDays(1);
        }

        private async Task CreateForPreviousDayAsync(DateTime now, CancellationToken cancellationToken)
        {
            var reportDate = DateOnly.FromDateTime(now).AddDays(-1);

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var documents = scope.ServiceProvider.GetRequiredService<PortionDocumentService>();
                var created = await documents.CreateForDateAsync(reportDate, cancellationToken);

                _logger.LogInformation(
                    "Снимок порционника за {ReportDate}: создано документов {Count}.",
                    reportDate,
                    created);
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Не удалось создать снимок порционника за {ReportDate}.",
                    reportDate);
            }
        }

        private async Task<bool> DelayUntilAsync(DateTime target, CancellationToken cancellationToken)
        {
            var delay = target - _calendar.LocalNow;

            if (delay <= TimeSpan.Zero)
            {
                return true;
            }

            try
            {
                await Task.Delay(delay, cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }
}
