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
        /// Стол (диета) по Певзнеру, 1–15. Пусто — стол не назначен.
        /// Заполняется в порционнике («Документация») и на странице «Пациенты (Самсон)»;
        /// в форме палат не редактируется.
        /// </summary>
        public int? Diet { get; set; }

        /// <summary>
        /// Тип финансирования лечения: ОМС, бюджет или платно. <c>null</c> — не задан.
        /// В витрине МИС этого поля нет (там источник финансирования — свойство действия),
        /// поэтому значение выставляется вручную на странице «Пациенты (Самсон)».
        /// В форме палат и при импорте витрины НЕ меняется.
        /// </summary>
        public FundingType? FundingType { get; set; }

        /// <summary>
        /// Разрешён выход из отделения. По умолчанию разрешён (true) — в том числе
        /// у пациентов, созданных до появления поля (значение колонки по умолчанию).
        /// </summary>
        public bool CanLeave { get; set; } = true;

        /// <summary>Разрешено посещение. По умолчанию разрешено (true).</summary>
        public bool CanVisit { get; set; } = true;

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
