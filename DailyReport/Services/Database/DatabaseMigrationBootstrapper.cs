using System.Data;
using DailyReport.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DailyReport.Services.Database
{
    /// <summary>
    /// Применение неприменённых EF-миграций при старте приложения.
    /// Если миграций нет — ничего не делает. Перед применением делает резервную
    /// копию SQLite-базы; при ошибке миграции приложение не стартует.
    /// </summary>
    public static class DatabaseMigrationBootstrapper
    {
        public static void ApplyPendingMigrations(ApplicationContext context, ILogger? logger = null)
        {
            // Инструменты EF (dotnet ef migrations add / database update) не должны
            // запускать автомиграцию в процессе design-time.
            if (EF.IsDesignTime)
            {
                return;
            }

            try
            {
                var pending = context.Database.GetPendingMigrations().ToList();
                if (pending.Count == 0)
                {
                    logger?.LogInformation("Неприменённых миграций нет.");
                    return;
                }

                logger?.LogInformation(
                    "Обнаружено неприменённых миграций: {PendingCount}. Применяем: {Migrations}",
                    pending.Count,
                    string.Join(", ", pending));

                var backupPath = BackupSqliteDatabase(context, logger);

                context.Database.Migrate();

                logger?.LogInformation(
                    "Миграции применены: {AppliedCount}.{BackupSuffix}",
                    pending.Count,
                    string.IsNullOrEmpty(backupPath) ? string.Empty : $" Резервная копия: {backupPath}");
            }
            catch (Exception ex)
            {
                logger?.LogCritical(ex, "Не удалось применить миграции базы данных при старте приложения.");
                throw;
            }
        }

        private static string? BackupSqliteDatabase(ApplicationContext context, ILogger? logger)
        {
            if (!context.Database.IsSqlite())
            {
                return null;
            }

            var connection = context.Database.GetDbConnection();
            if (connection is not SqliteConnection sqliteConnection)
            {
                return null;
            }

            var dataSource = sqliteConnection.DataSource;
            if (string.IsNullOrWhiteSpace(dataSource)
                || dataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var databasePath = Path.GetFullPath(dataSource);
            if (!File.Exists(databasePath))
            {
                return null;
            }

            var directory = Path.GetDirectoryName(databasePath);
            if (string.IsNullOrEmpty(directory))
            {
                directory = Directory.GetCurrentDirectory();
            }

            var backupName = $"{Path.GetFileName(databasePath)}.bak-{DateTime.Now:yyyyMMdd-HHmmss}";
            var backupPath = Path.Combine(directory, backupName);
            var suffix = 1;
            while (File.Exists(backupPath))
            {
                backupPath = Path.Combine(directory, $"{backupName}-{suffix++}");
            }

            var wasClosed = sqliteConnection.State != ConnectionState.Open;
            if (wasClosed)
            {
                sqliteConnection.Open();
            }

            try
            {
                using var backupConnection = new SqliteConnection(
                    new SqliteConnectionStringBuilder { DataSource = backupPath }.ToString());
                backupConnection.Open();
                sqliteConnection.BackupDatabase(backupConnection);
            }
            finally
            {
                if (wasClosed)
                {
                    sqliteConnection.Close();
                }
            }

            logger?.LogInformation("Создана резервная копия базы данных перед миграцией: {BackupPath}", backupPath);
            return backupPath;
        }
    }
}
