namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Возраст пациента, посчитанный из даты рождения на отчётные сутки.
    /// Формат совпадает с тем, что показывает интерфейс: «62 г.», «7 мес.», «5 дн.».
    /// </summary>
    public static class SamsonMartAge
    {
        public static int FullYears(DateOnly birth, DateOnly on)
        {
            var years = on.Year - birth.Year;
            if (on < birth.AddYears(years))
            {
                years--;
            }

            return Math.Max(0, years);
        }

        public static int FullMonths(DateOnly birth, DateOnly on)
        {
            var months = (on.Year - birth.Year) * 12 + on.Month - birth.Month;
            if (on.Day < birth.Day)
            {
                months--;
            }

            return Math.Max(0, months);
        }

        /// <summary>Ребёнок — младше 18 полных лет. Без даты рождения считаем взрослым.</summary>
        public static bool IsChild(DateOnly? birth, DateOnly on)
            => birth is not null && FullYears(birth.Value, on) < 18;

        public static string Format(DateOnly? birth, DateOnly on)
        {
            if (birth is null)
            {
                return string.Empty;
            }

            var years = FullYears(birth.Value, on);
            if (years >= 1)
            {
                return $"{years} г.";
            }

            var months = FullMonths(birth.Value, on);
            if (months >= 1)
            {
                return $"{months} мес.";
            }

            var days = Math.Max(0, on.DayNumber - birth.Value.DayNumber);
            return $"{days} дн.";
        }
    }
}
