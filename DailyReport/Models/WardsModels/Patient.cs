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
        /// Идентификатор пациента в витрине МИС «Самсон» (<c>client_id</c>).
        /// Сопоставление при импорте идёт ТОЛЬКО по нему: ФИО не уникально
        /// и идентификатором не является. <c>null</c> — запись создана вручную
        /// либо загружена до появления поля; совпадение по ФИО НЕ подставляется.
        /// </summary>
        public int? SamsonId { get; set; }

        public DateTime HospitalisationDate { get; set; }
        public bool HasRash { get; set; }
        public bool IsUntochable { get; set; }
        public bool IsDisodered { get; set; }
        public bool HasCareRisk { get; set; }

        /// <summary>
        /// Диета пациента из набора печатного порционника (форма № 1-84):
        /// ОВД, ВБД 9, ВБД 9 б/м, ЩД, ЩД б/м, 0-6мес, 6-12мес, 6-12 мес б/м, зонд.
        /// Пусто — диета не назначена. Заполняется на странице «Пациенты (Самсон)»
        /// и в прототипе «Документация»; в форме палат не редактируется.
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
        /// Ухаживающий: в витрине МИАС заполнен caregiver (<c>needs_care</c>).
        /// Приходит из витрины и обновляется импортом. Порцию ОВД в порционнике даёт
        /// ребёнку младше 4 лет по одному признаку, а с 4 лет — только вместе со статусом
        /// с эффектом <c>Caregiver</c> («нуждается в уходе»); в «Кол-во больных» и
        /// возрастные строки не входит. В форме палат не меняется.
        /// </summary>
        public bool HasCaregiver { get; set; }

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
