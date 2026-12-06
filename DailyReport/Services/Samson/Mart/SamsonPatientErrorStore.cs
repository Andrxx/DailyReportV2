using System.Collections.Concurrent;

namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Ошибки сопоставления пациентов последнего импорта, по отделениям.
    ///
    /// Живут в памяти, как время обновления витрины: пересоздаются при каждом
    /// импорте, переживают перерисовку страницы, но не перезапуск приложения.
    /// Отдельной таблицы диагностики намеренно нет: разбирать эти ошибки будем
    /// после согласования с администратором МИС, хранить историю не требуется.
    /// </summary>
    public sealed class SamsonPatientErrorStore
    {
        private readonly ConcurrentDictionary<int, IReadOnlyList<SamsonPatientIssue>> _byDepartment = new();

        /// <summary>Заменить ошибки отделения результатом последнего импорта.</summary>
        public void Set(int departmentId, IReadOnlyList<SamsonPatientIssue> issues)
        {
            if (issues.Count == 0)
            {
                _byDepartment.TryRemove(departmentId, out _);
                return;
            }

            _byDepartment[departmentId] = issues;
        }

        /// <summary>Ошибки последнего импорта отделения; пустой список — проблем нет.</summary>
        public IReadOnlyList<SamsonPatientIssue> Get(int departmentId)
            => _byDepartment.TryGetValue(departmentId, out var issues)
                ? issues
                : Array.Empty<SamsonPatientIssue>();
    }
}
