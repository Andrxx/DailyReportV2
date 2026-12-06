using DailyReport.Models;
using DailyReport.Services.Samson.Mart;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DailyReport.Services.Samson.Refresh
{
    /// <summary>
    /// Один цикл обновления витрины: gate → запуск ETL → ожидание свежести →
    /// ОДНО чтение витрины → импорт всех сопоставленных отделений → фиксация времени
    /// фиксации данных.
    ///
    /// Витрина читается РОВНО ОДИН раз за цикл: повторное чтение нарушило бы
    /// ограничение «не чаще одного обращения в 30 секунд», а также могло бы поймать
    /// смесь двух пачек ETL.
    /// </summary>
    public sealed class MartRefreshService : IMartRefreshService
    {
        private readonly IMartRefreshCoordinator _coordinator;
        private readonly IEnumerable<IMartEtlTrigger> _triggers;
        private readonly ISamsonMartReader _reader;
        private readonly SamsonMartImportService _import;
        private readonly ApplicationContext _context;
        private readonly MartRefreshOptions _options;

        public MartRefreshService(
            IMartRefreshCoordinator coordinator,
            IEnumerable<IMartEtlTrigger> triggers,
            ISamsonMartReader reader,
            SamsonMartImportService import,
            ApplicationContext context,
            IOptions<MartRefreshOptions> options)
        {
            _coordinator = coordinator;
            _triggers = triggers;
            _reader = reader;
            _import = import;
            _context = context;
            _options = options.Value;
        }

        public MartRefreshStatus GetStatus() => _coordinator.GetStatus();

        public async Task<MartRefreshStatus> RefreshAsync(
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            var lease = _coordinator.TryAcquire(DateTimeOffset.UtcNow);

            // Cooldown активен: к витрине НЕ обращаемся, отдаём остаток секунд.
            if (lease.IsThrottled)
            {
                return _coordinator.GetStatus();
            }

            // Чужая попытка уже идёт: ждём её результат, второй вызов не делаем.
            if (lease.IsJoiner)
            {
                if (lease.Completion is null)
                {
                    return _coordinator.GetStatus();
                }

                return await lease.Completion.WaitAsync(cancellationToken);
            }

            try
            {
                return await RunAsync(lease, reportDate, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                _coordinator.ReportFailure(lease, "Обновление отменено.");
                return _coordinator.GetStatus();
            }
            catch (Exception ex)
            {
                _coordinator.ReportFailure(lease, ex.Message);
                return _coordinator.GetStatus();
            }
            finally
            {
                _coordinator.Complete(lease);
            }
        }

        private async Task<MartRefreshStatus> RunAsync(
            MartRefreshLease lease,
            DateOnly reportDate,
            CancellationToken cancellationToken)
        {
            var trigger = ResolveTrigger();

            _coordinator.ReportProgress(lease, MartRefreshPhase.Triggering);

            var triggerResult = await trigger.TriggerAsync(reportDate, cancellationToken);

            if (!triggerResult.Accepted)
            {
                _coordinator.ReportFailure(
                    lease,
                    triggerResult.Error ?? "Не удалось запустить обновление витрины.");

                return _coordinator.GetStatus();
            }

            _coordinator.ReportProgress(lease, MartRefreshPhase.WaitingEtl);

            var previous = _coordinator.GetStatus().DataAsOf;
            var fresh = await trigger.WaitUntilFreshAsync(
                triggerResult,
                previous,
                TimeSpan.FromSeconds(_options.EtlTimeoutSeconds > 0 ? _options.EtlTimeoutSeconds : 15),
                cancellationToken);

            if (!fresh)
            {
                _coordinator.ReportFailure(
                    lease,
                    "Витрина не обновилась за отведённое время: данные остались прежними.");

                return _coordinator.GetStatus();
            }

            _coordinator.ReportProgress(lease, MartRefreshPhase.Reading);

            var read = await _reader.ReadAsync(reportDate, cancellationToken);

            if (!read.Success || read.Slice is null)
            {
                _coordinator.ReportFailure(
                    lease,
                    read.Error ?? "Витрина недоступна, данные не менялись.");

                return _coordinator.GetStatus();
            }

            var slice = read.Slice;

            _coordinator.ReportProgress(lease, MartRefreshPhase.Importing);

            var import = ImportAll(slice);

            _coordinator.ReportSuccess(
                lease,
                slice.SnapshotAt,
                BuildDepartmentTimes(slice),
                import.Message);

            return _coordinator.GetStatus();
        }

        private IMartEtlTrigger ResolveTrigger()
        {
            var trigger = _triggers.FirstOrDefault(t => t.Source == _options.Source);

            // Регистрация обоих триггеров — требование DI; отсутствие нужного
            // означает ошибку конфигурации, а не штатную ситуацию.
            return trigger
                ?? throw new InvalidOperationException(
                    $"Не зарегистрирован триггер ETL для источника «{_options.Source}».");
        }

        /// <summary>
        /// Импорт всех сопоставленных отделений ИЗ ОДНОГО среза. Отделение сопоставляется
        /// по числовому id витрины, а если его нет (реальная <c>fact_active_movement</c>
        /// отдаёт только текст) — по <c>department_name</c>. Пациенты без палаты и с
        /// несопоставленным местом тоже импортируются: доска покажет их отдельными блоками.
        /// </summary>
        private (int Departments, int Created, int Updated, int Deleted, int Skipped, string Message) ImportAll(
            SamsonMartSlice slice)
        {
            var departments = _context.Departments
                .AsNoTracking()
                .Select(d => new { d.Id, d.Name })
                .ToList();

            var departmentsTouched = 0;
            var created = 0;
            var updated = 0;
            var skipped = 0;

            // Отделения витрины, которых нет в нашей таблице соответствия
            // (например «Приемно-диагностическое отделение»). Их пациенты
            // НЕ импортируются, отделение не создаётся и не переименовывается —
            // но пользователь должен видеть, что данные пропущены, а не потеряны.
            var unmapped = slice.Rows
                .Where(r => SamsonDepartmentMap.ResolveOurDepartment(r.DepartmentId, r.DepartmentName) == 0)
                .Select(r => (r.DepartmentName ?? string.Empty).Trim())
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var department in departments)
            {
                var rowsForDepartment = slice.Rows
                    .Where(r => SamsonDepartmentMap.ResolveOurDepartment(r.DepartmentId, r.DepartmentName) == department.Id)
                    .ToList();

                if (rowsForDepartment.Count == 0)
                {
                    continue;
                }

                var result = _import.ImportWardPatientsFromSlice(
                    slice,
                    department.Id,
                    department.Name,
                    // Удаление делается ОДИН раз после цикла: иначе пациент,
                    // переведённый в другое отделение, был бы удалён в прежнем
                    // отделении раньше, чем его перенесёт новое (и потерял бы
                    // диету, финансирование и разрешения).
                    deleteStale: false);

                if (!result.Success)
                {
                    skipped++;
                    continue;
                }

                departmentsTouched++;
                created += result.Created;
                updated += result.Updated;
                skipped += result.Skipped;
            }

            // Витрина — единственный источник истины по составу пациентов:
            // кого в её срезе нет, того удаляем. Область — только отделения,
            // представленные в срезе (см. RemovePatientsMissingFromSlice).
            var deleted = _import.RemovePatientsMissingFromSlice(slice);

            if (departmentsTouched == 0)
            {
                return (0, 0, 0, deleted, skipped,
                    "Витрина прочитана: изменений для палат нет." + UnmappedSuffix(unmapped));
            }

            return (departmentsTouched, created, updated, deleted, skipped,
                $"Палаты обновлены по витрине: отделений {departmentsTouched}, " +
                $"добавлено {created}, обновлено {updated}, удалено {deleted}, " +
                $"пропущено {skipped}." +
                UnmappedSuffix(unmapped));
        }

        /// <summary>Хвост сообщения о подразделениях витрины, которых нет в таблице соответствия.</summary>
        private static string UnmappedSuffix(IReadOnlyList<string> unmapped)
        {
            if (unmapped.Count == 0)
            {
                return string.Empty;
            }

            var names = string.Join(", ", unmapped.Select(name => $"«{name}»"));
            return $" Не сопоставлены с отделениями и пропущены: {names}.";
        }

        /// <summary>
        /// Время фиксации по КАЖДОМУ нашему отделению. Ключ — наш <c>Department.Id</c>,
        /// потому что страницы знают только его. Отделение без собственного времени
        /// получает общее время снимка.
        /// </summary>
        private static IReadOnlyDictionary<int, DateTimeOffset> BuildDepartmentTimes(SamsonMartSlice slice)
        {
            var times = new Dictionary<int, DateTimeOffset>();

            foreach (var entry in SamsonDepartmentMap.Entries)
            {
                if (slice.DepartmentDataAsOf.TryGetValue(entry.SamsonId, out var own))
                {
                    times[entry.OurDepartmentId] = own;
                }
                else
                {
                    times[entry.OurDepartmentId] = slice.SnapshotAt;
                }
            }

            return times;
        }
    }
}
