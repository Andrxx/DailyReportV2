namespace DailyReport.Models.WardsModels
{
    /// <summary>
    /// Тип финансирования лечения пациента. В витрине МИС «Самсон» этого поля нет,
    /// поэтому значение выставляется вручную на странице «Пациенты (Самсон)».
    /// <c>null</c> в <see cref="Patient.FundingType"/> — тип не задан.
    /// </summary>
    public enum FundingType
    {
        /// <summary>ОМС.</summary>
        Oms = 0,

        /// <summary>Бюджет.</summary>
        Budget = 1,

        /// <summary>Платно.</summary>
        Paid = 2
    }
}
