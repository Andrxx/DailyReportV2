namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Транспорт витрины: отдаёт срез «пациенты отделений» на отчётные сутки.
    ///
    /// Реализации:
    /// - <see cref="MockSamsonMartReader"/> — захардкоженный срез на три линейных отделения
    ///   (для разработки и демонстрации, боевой витрины на машине разработчика нет);
    /// - на сервере — отдельный класс, читающий PostgreSQL через ADO.NET (Npgsql),
    ///   без второго <c>DbContext</c>: витрина чужая, миграции к ней не применяются.
    ///
    /// Читать нужно ОДИН срез целиком: отделения отдельными запросами брать нельзя,
    /// иначе можно поймать смесь двух пачек.
    /// </summary>
    public interface ISamsonMartReader
    {
        /// <summary>
        /// Читает срез на указанные отчётные сутки. <paramref name="reportDate"/> нужен
        /// для мок-источника (он якорит времена событий к запрошенным суткам);
        /// реальная витрина всегда отдаёт текущий срез.
        /// </summary>
        Task<SamsonMartReadResult> ReadAsync(DateOnly reportDate, CancellationToken cancellationToken = default);
    }
}
