using System.Text;

namespace DailyReport.Services.Wards
{
    /// <summary>
    /// Диагноз пациента для витрины палат — ТОЛЬКО код МКБ-10.
    ///
    /// В нашей базе код хранится не всегда и не всегда в чистом виде: у исторических
    /// записей <see cref="Models.WardsModels.Patient.MkbCode"/> пуст, а
    /// <see cref="Models.WardsModels.Patient.Diagnos"/> содержит либо код с точкой,
    /// запятой или кириллической буквой-двойником («В20.7», «А41,9», «j18.9»),
    /// либо короткое название («пнев», «оки»). Показывать название в колонке
    /// «Диагноз» нельзя — дизайн страницы требует МКБ.
    ///
    /// Поэтому код вычисляется при ПОКАЗЕ, без записи в БД:
    /// 1. нормализуем <c>MkbCode</c>;
    /// 2. если его нет — нормализуем <c>Diagnos</c>, если он похож на код;
    /// 3. если и это не код — раскладываем известные исторические сокращения
    ///    по тому же соответствию, которым раньше заполняли <c>Patients.MkbCode</c>.
    ///
    /// Это ТОЛЬКО отображение: клинические решения по этим кодам не принимаются,
    /// модель и база не меняются.
    /// </summary>
    public static class PatientDiagnosis
    {
        /// <summary>
        /// Кириллические буквы, которые в исторических записях стоят вместо латинских
        /// («В20.7» вместо «B20.7»). Остальные буквы кириллицы кодом не считаются.
        /// </summary>
        private static readonly Dictionary<char, char> Lookalikes = new()
        {
            ['А'] = 'A', ['В'] = 'B', ['С'] = 'C', ['Е'] = 'E', ['Н'] = 'H',
            ['К'] = 'K', ['М'] = 'M', ['О'] = 'O', ['Р'] = 'P', ['Т'] = 'T',
            ['У'] = 'Y', ['Х'] = 'X',
            ['а'] = 'A', ['в'] = 'B', ['с'] = 'C', ['е'] = 'E', ['н'] = 'H',
            ['к'] = 'K', ['м'] = 'M', ['о'] = 'O', ['р'] = 'P', ['т'] = 'T',
            ['у'] = 'Y', ['х'] = 'X'
        };

        /// <summary>
        /// Исторические названия и сокращения из <c>Patients.Diagnos</c>. Соответствие
        /// взято из ручного заполнения <c>MkbCode</c> для прод-копии (см. AGENTS.md):
        /// новые коды приходят из витрины, здесь — только добор для старых строк.
        /// </summary>
        private static readonly Dictionary<string, string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
        {
            ["пнев"] = "J189",
            ["пневм"] = "J189",
            ["пневмония"] = "J189",
            ["внебольничная пневмония"] = "J189",
            ["оки"] = "A090",
            ["орви"] = "J069",
            ["ори"] = "J069",
            ["орз"] = "J069",
            ["ринофарингит"] = "J069",
            ["грипп"] = "J111",
            ["ковид"] = "U071",
            ["ковид-19"] = "U071",
            ["covid"] = "U071",
            ["covid-19"] = "U071",
            ["брон"] = "J40",
            ["бронхит"] = "J40",
            ["острый бронхит"] = "J209",
            ["бронхиолит"] = "J219",
            ["тонз"] = "J039",
            ["тонзиллит"] = "J039",
            ["менингит"] = "G039",
            ["сепс"] = "A419",
            ["сепсис"] = "A419",
            ["гепатит"] = "B169",
            ["гепатит b"] = "B169",
            ["пиелонефрит"] = "N12",
            ["острый пиелонефрит"] = "N10",
            ["анемия"] = "D649",
            ["аппендицит"] = "K359",
            ["гипертония"] = "I10",
            ["онмк"] = "I64",
            ["ибс"] = "I259",
            ["язвенная болезнь"] = "K259",
            ["хобл"] = "J441",
            ["сд 2 типа"] = "E119",
            ["герпес"] = "B009",
            ["лишай"] = "B359"
        };

        /// <summary>Код МКБ для показа либо <c>null</c>, если кода нет ни в одном поле.</summary>
        public static string? CodeFor(string? mkbCode, string? diagnos)
            => AsCode(mkbCode)
               ?? FromKnownName(mkbCode)
               ?? AsCode(diagnos)
               ?? FromKnownName(diagnos);

        /// <summary>
        /// Приводит значение к коду МКБ либо возвращает <c>null</c>, если это не код:
        /// буква латиницы (или её кириллический двойник), две-три цифры, допустимы
        /// разделители точка/запятая/дробь/дефис/пробел. Если в исходном значении была
        /// точка, у четырёхзначного кода она сохраняется при показе (<c>«В20.7»</c> →
        /// <c>B20.7</c>, <c>«J069»</c> без точки остаётся <c>J069</c>).
        /// </summary>
        public static string? AsCode(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var builder = new StringBuilder(value.Length);
            var hasDot = false;

            foreach (var symbol in value)
            {
                if (symbol is '.' or ',' or '/' or '\\' or '-' || char.IsWhiteSpace(symbol))
                {
                    if (symbol == '.')
                    {
                        hasDot = true;
                    }

                    continue;
                }

                var latin = Lookalikes.TryGetValue(symbol, out var mapped) ? mapped : symbol;
                var upper = char.ToUpperInvariant(latin);

                if (upper is >= 'A' and <= 'Z')
                {
                    builder.Append(upper);
                }
                else if (upper is >= '0' and <= '9')
                {
                    builder.Append(upper);
                }
                else
                {
                    // Посторонний символ (кириллица, не являющаяся двойником, знак и т. п.):
                    // это не код МКБ.
                    return null;
                }
            }

            var code = builder.ToString();

            if (code.Length is < 3 or > 4)
            {
                return null;
            }

            if (code[0] is < 'A' or > 'Z')
            {
                return null;
            }

            for (var index = 1; index < code.Length; index++)
            {
                if (!char.IsDigit(code[index]))
                {
                    return null;
                }
            }

            return code.Length == 4 && hasDot
                ? $"{code[..3]}.{code[3]}"
                : code;
        }

        private static string? FromKnownName(string? value)
        {
            var text = value?.Trim().TrimEnd('.').Trim();
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            return KnownNames.TryGetValue(text, out var code) ? code : null;
        }
    }
}
