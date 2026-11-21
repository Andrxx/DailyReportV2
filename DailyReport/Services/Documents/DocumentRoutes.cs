namespace DailyReport.Services.Documents;

/// <summary>
/// Маршруты раздела «Документация» (печатные формы отделений).
/// Ссылки и навигация строятся только через эти константы: при переезде раздела
/// меняется один файл, а не разметка страниц.
/// </summary>
public static class DocumentRoutes
{
    /// <summary>Список отделений, у которых есть документы.</summary>
    public const string Index = "/documents";

    /// <summary>Набор документов отделения (шаблон для <see cref="Department"/>).</summary>
    public const string DepartmentTemplate = "/documents/{0}";

    /// <summary>Один бланк отделения (шаблон для <see cref="Document"/>).</summary>
    public const string DocumentTemplate = "/documents/{0}/{1}";

    public static string Department(int departmentId) =>
        string.Format(DepartmentTemplate, departmentId);

    public static string Document(int departmentId, string key) =>
        string.Format(DocumentTemplate, departmentId, key);

    /// <summary>Порционник — первый документ раздела (ключ <see cref="DocumentCatalog.MenuKey"/>).</summary>
    public static string Menu(int departmentId) =>
        Document(departmentId, DocumentCatalog.MenuKey);
}
