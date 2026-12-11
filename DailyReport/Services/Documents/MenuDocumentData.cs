using DailyReport.Models.WardsModels;

namespace DailyReport.Services.Documents;

/// <summary>
/// Данные порционника на текущий момент: палаты с пациентами и их диеты.
/// Снимок строится из фактов палат (<c>Wards</c>/<c>Patients</c>), а не из сводки.
/// </summary>
public sealed class MenuDocumentData
{
    public int DepartmentId { get; init; }

    public string DepartmentName { get; init; } = string.Empty;

    /// <summary>Отчётные сутки, на которые печатается документ (граница 07:00).</summary>
    public DateOnly ReportDate { get; init; }

    public List<MenuWard> Wards { get; init; } = new();

    public int PatientCount => Wards.Sum(w => w.Patients.Count);

    /// <summary>Сколько пациентов без диеты — это блокирует сохранение и печать.</summary>
    public int MissingDietCount => Wards.Sum(w => w.Patients.Count(p => p.Diet is null));
}

public sealed class MenuWard
{
    public string Number { get; init; } = string.Empty;

    public List<MenuPatient> Patients { get; init; } = new();
}

public sealed class MenuPatient
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string AgeText { get; init; } = string.Empty;

    public string Diagnosis { get; init; } = string.Empty;

    /// <summary>Диета из набора порционника. <c>null</c> — диета не назначена.</summary>
    public PatientDiet? Diet { get; set; }
}
