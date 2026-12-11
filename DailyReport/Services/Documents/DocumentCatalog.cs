namespace DailyReport.Services.Documents;

/// <summary>
/// Вид документа раздела «Документация»: строковый ключ (попадает в адрес),
/// название для карточки и короткое пояснение.
/// </summary>
public sealed record DocumentKind(string Key, string Title, string Description);

/// <summary>
/// Каталог видов документов. Хранится В КОДЕ, как и <c>SummaryRowCatalog</c>:
/// в БД виды документов не заводятся. Ключ документа не зависит от подписи и
/// не меняется при переименовании бланка.
/// </summary>
public static class DocumentCatalog
{
    /// <summary>Порционник: палаты, пациенты, диеты, дежурная медсестра.</summary>
    public const string MenuKey = "menu";

    private static readonly DocumentKind MenuKind = new(
        MenuKey,
        "Порционник",
        "Палаты отделения, пациенты, диеты из набора бланка и дежурная медицинская сестра.");

    public static IReadOnlyList<DocumentKind> All { get; } = new[] { MenuKind };

    public static DocumentKind? Find(string? key) =>
        All.FirstOrDefault(kind => string.Equals(kind.Key, key, StringComparison.OrdinalIgnoreCase));
}
