namespace DailyReport.Models.Reports
{
    /// <summary>
    /// Сохранённый печатный документ (снимок формы) для истории. Одна строка —
    /// один документ за отчётные сутки отделения. Содержимое формы лежит в
    /// <see cref="PayloadJson"/>, чтобы изменение бланка не требовало миграций.
    /// </summary>
    public class DocumentSnapshot
    {
        public int Id { get; set; }

        /// <summary>Тип документа, например <see cref="DocumentTypes.PortionSheet"/>.</summary>
        public string DocumentType { get; set; } = string.Empty;

        public int Department { get; set; }

        /// <summary>Учётные сутки, за которые сформирован документ.</summary>
        public DateOnly ReportDate { get; set; }

        /// <summary>Сериализованный бланк документа.</summary>
        public string PayloadJson { get; set; } = string.Empty;

        /// <summary>Фактические дата и время сохранения (для аудита, в бланк не выводятся).</summary>
        public DateTime CreatedAt { get; set; }

        /// <summary>
        /// Замечания, зафиксированные при формировании снимка: каких данных
        /// не хватало у пациентов. <c>null</c> — проверка не выполнялась
        /// (снимки, созданные до её появления).
        /// </summary>
        public string? IssuesJson { get; set; }

        /// <summary>
        /// Момент ручного исправления снимка. <c>null</c> — снимок не правился.
        /// Список замечаний при правке не меняется: он остаётся аудитом.
        /// </summary>
        public DateTime? EditedAt { get; set; }
    }

    /// <summary>Стабильные ключи типов документов в таблице снимков.</summary>
    public static class DocumentTypes
    {
        public const string PortionSheet = "portion";
    }
}
