using System.ComponentModel.DataAnnotations.Schema;

namespace DailyReport.Models.WardsModels
{
    public class Patient
    {
        public int Id { get; set; }
        public int Department { get; set; }
        public string WardNumber { get; set; }
        public string Name { get; set; }
        public string Male { get; set; }
        public int Age { get; set; }
        public int? AgeMonts { get; set; }
        public string? sAge { get; set; }
        public string Diagnos { get; set; }
        public string? MkbCode { get; set; }

        /// <summary>
        /// Номер койки в боксе из витрины МИАС (<c>bed_custom</c>): «1», «2», «6 Д»,
        /// «кроватка», «кювез». <c>null</c> — витрина место не отдала.
        /// </summary>
        public string? BedNumber { get; set; }

        /// <summary>
        /// Транспортабельность пациента: строковый код из секции
        /// <c>Transportability</c> в <c>appsettings.json</c> (например,
        /// <c>ambulatory</c>). <c>null</c> — значение не задано.
        /// Заполняется импортом витрины МИАС, в форме палат не редактируется.
        /// </summary>
        public string? Transportability { get; set; }

        /// <summary>
        /// Идентификатор пациента в витрине МИС «Самсон» (<c>client_id</c>).
        /// Сопоставление при импорте идёт ТОЛЬКО по нему: ФИО не уникально
        /// и идентификатором не является. <c>null</c> — запись создана вручную
        /// либо загружена до появления поля; совпадение по ФИО НЕ подставляется.
        /// </summary>
        public int? SamsonId { get; set; }

        public DateTime HospitalisationDate { get; set; }

        /// <summary>
        /// Дата рождения из витрины МИАС (<c>patient_birth_date</c>). Используется
        /// для точного возраста в печатных формах: 1–4 года — годы и месяцы,
        /// до года — месяцы и дни. <c>null</c> — дата неизвестна.
        /// </summary>
        public DateOnly? BirthDate { get; set; }

        public bool HasRash { get; set; }
        public bool IsUntochable { get; set; }
        public bool IsDisodered { get; set; }
        public bool HasCareRisk { get; set; }

        /// <summary>
        /// Диета пациента из набора печатного порционника (форма № 1-84):
        /// ОВД, ВБД 9, ВБД 9 б/м, ЩД, ЩД б/м. Зондовое питание — отдельный статус,
        /// не диета. Пусто — диета не назначена. Заполняется на странице
        /// «Пациенты (Самсон)» и в прототипе «Документация»; в форме палат не редактируется.
        /// </summary>
        public PatientDiet? Diet { get; set; }

        /// <summary>
        /// Тип финансирования лечения: ОМС, бюджет или платно. <c>null</c> — не задан.
        /// В витрине МИС этого поля нет (там источник финансирования — свойство действия),
        /// поэтому значение выставляется вручную на странице «Пациенты (Самсон)».
        /// В форме палат и при импорте витрины НЕ меняется.
        /// </summary>
        public FundingType? FundingType { get; set; }

        /// <summary>
        /// Ухаживающий: в витрине МИАС заполнен caregiver (<c>caregiver_client_id</c>
        /// или <c>caregiver_full_name</c>). Значение сохраняется всегда, но на порционник
        /// больше не влияет: питание ухаживающему даёт только патронаж
        /// (<see cref="HasPatronage"/>). В форме палат не меняется.
        /// </summary>
        public bool HasCaregiver { get; set; }

        /// <summary>
        /// Патронаж: в витрине МИАС заполнено поле <c>patronage</c>. Только этот
        /// признак даёт ухаживающему порцию ОВД в порционнике и строку в печатном
        /// списке пациентов; возраст, статус «нуждается в уходе» и
        /// <see cref="HasCaregiver"/> не учитываются. В форме палат не меняется.
        /// </summary>
        public bool HasPatronage { get; set; }

        /// <summary>
        /// Идентификатор ухаживающего в витрине (<c>caregiver_client_id</c>).
        /// Нужен, чтобы отличить «мать уже учтена по другому ребёнку» от
        /// «патронаж не отмечен». <c>null</c> — витрина не заполнила.
        /// </summary>
        public int? CaregiverClientId { get; set; }

        /// <summary>
        /// ФИО ухаживающего из витрины (<c>caregiver_full_name</c>). Запасной ключ,
        /// если <see cref="CaregiverClientId"/> не заполнен.
        /// </summary>
        public string? CaregiverName { get; set; }

        /// <summary>
        /// Статусы пациента: набор стабильных кодов из секции <c>PatientStatuses</c>
        /// в <c>appsettings.json</c> («нуждается в уходе», «военнослужащий»,
        /// «ребёнок-инвалид», «инвалид», соцстатусы витрины). Хранится JSON-массивом
        /// в <c>TEXT</c> (primitive collection EF). Пустой список — статусов нет.
        /// Ручные статусы выбираются на странице «Пациенты (Самсон)»; витринные
        /// пересобирает импорт. В форме палат набор не меняется.
        /// </summary>
        public List<string> StatusCodes { get; set; } = new();

        /// <summary>
        /// Разрешён выход из отделения. По умолчанию разрешён (true) — в том числе
        /// у пациентов, созданных до появления поля (значение колонки по умолчанию).
        /// </summary>
        public bool CanLeave { get; set; } = true;

        /// <summary>
        /// Посещения пациента: запрещены (по умолчанию), разрешены или смена
        /// ухаживающего. Заполняется на доске «Пациенты (Самсон)»; в форме палат
        /// и при импорте витрины не меняется. В «Листе посещения» печатаются
        /// только «разрешены» и «смена ухаживающего».
        /// </summary>
        public PatientVisit Visit { get; set; } = PatientVisit.Forbidden;

    }

    public class WardTransferData
    {
        public string? WardNumber { get; set; }
        public int PatientId { get; set; }
    }


    //public class ShortPatient
    //{
    //    public int PatientId { get; set; }
    //    public int Department { get; set; }
    //    public int WardId { get; set; }
    //    [ForeignKey("WardId")]
    //    public virtual ShortWard? Ward { get; set; }
    //    public string Gender { get; set; }
    //    public string Diagnos { get; set; }
    //    public string? HospitalisationDate { get; set; }
    //    public int Age { get; set; }
    //    public int? AgeMonth { get; set; }
    //}
}
