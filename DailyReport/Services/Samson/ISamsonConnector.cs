namespace DailyReport.Services.Samson
{
    /// <summary>
    /// Транспорт к коннектору МИС «Самсон». Отвечает ТОЛЬКО за получение сводки:
    /// не знает ни про нашу БД, ни про маппинг в <c>DepReport</c>.
    ///
    /// Возвращает контрактный объект <see cref="SamsonDepartmentReport"/>
    /// (<c>DepartmentReport</c> из <c>docs/samson/api-contract-svodka.md</c>, § 5).
    /// Разбор и запись — в <see cref="SamsonImportService"/> и
    /// <see cref="SamsonReportMapper"/>.
    ///
    /// Сейчас реализация — <see cref="MockSamsonConnector"/> (данные в процессе, без HTTP).
    /// Когда появится Python-коннектор, интерфейс останется прежним, а реализацией станет
    /// HTTP-клиент с адресом из секции <c>Samson</c> конфигурации.
    /// </summary>
    public interface ISamsonConnector
    {
        /// <summary>
        /// Сводка одного отделения за отчётные сутки.
        /// </summary>
        /// <param name="departmentId">Наш id отделения (в контракт не передаётся, нужен для мока).</param>
        /// <param name="departmentName">Имя отделения — основной маркер сопоставления.</param>
        /// <param name="reportDate">Отчётные сутки. Метод сразу принимает дату, чтобы
        /// включение прошлых суток не потребовало переписывать сервис.</param>
        /// <returns>Ответ коннектора или <c>null</c>, если данных нет.</returns>
        Task<SamsonDepartmentReport?> GetDepartmentReportAsync(
            int departmentId,
            string departmentName,
            DateOnly reportDate,
            CancellationToken cancellationToken = default);
    }
}
