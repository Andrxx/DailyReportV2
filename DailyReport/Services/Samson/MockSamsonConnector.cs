namespace DailyReport.Services.Samson
{
    /// <summary>
    /// МОК коннектора «Самсона». Возвращает захардкоженный контрактный ответ
    /// (<see cref="SamsonDepartmentReport"/>), отличаются только отделение и отчётные сутки.
    ///
    /// Зачем нужен: проверить всю цепочку «кнопка → сервис-загрузчик → разбор контракта →
    /// сохранение в БД» до того, как появится настоящий HTTP-коннектор. Форма ответа здесь
    /// ТАКАЯ ЖЕ, как в контракте: блоки <c>movement</c>, <c>diagnoses</c>, <c>social</c>,
    /// <c>oxygen</c>, <c>care</c> и служебные поля. Подмены «наша модель вместо DTO» больше нет.
    ///
    /// Значения шаблона:
    /// - движение 12/2 → 14/3, тождество сходится:
    ///   взрослые 12 + 3 + 1 − 0 − 2 − 0 = 14, дети 2 + 1 + 0 − 0 − 0 − 0 = 3;
    /// - диагнозы — СЫРЫЕ коды МКБ, сумма взрослых 14 и детей 3 (как требует контракт);
    /// - социальный статус, кислород и уход заполнены, чтобы проверить все блоки.
    /// </summary>
    public sealed class MockSamsonConnector : ISamsonConnector
    {
        /// <summary>
        /// Префикс «самсоновских» id. Специально НЕ совпадает с нашими id отделений
        /// (1–8, 21, 81, 82, 90, 101, 102, 104): так видно, что импорт не путает
        /// идентификаторы двух систем.
        /// </summary>
        public const int SamsonDepartmentIdOffset = 500_000;

        public Task<SamsonDepartmentReport?> GetDepartmentReportAsync(
            int departmentId,
            string departmentName,
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(departmentName))
            {
                return Task.FromResult<SamsonDepartmentReport?>(null);
            }

            var name = departmentName.Trim();

            var response = new SamsonDepartmentReport
            {
                SchemaVersion = "1.0",
                // Мок = прямой расчёт по «живой» МИС, поэтому время фиксации совпадает
                // с моментом ответа. У снимка здесь было бы время снятия снимка.
                AsOf = DateTimeOffset.Now,
                GeneratedAt = DateTimeOffset.Now,
                Date = reportDate.ToString("yyyy-MM-dd"),
                // Имя возвращаем эхом: коннектор отдаёт то отделение, которое попросили.
                DepartmentName = name,
                // Наш id в контракт не передаётся — по контракту здесь null.
                DepartmentId = null,
                Source = new SamsonSource
                {
                    OrgStructureId = SamsonDepartmentIdOffset + departmentId,
                    Code = $"MOCK-{departmentId}",
                    Name = name,
                    Path = $"МОК / {name}"
                },
                Movement = new SamsonMovement
                {
                    AtStart = Pair(12, 2),
                    Admitted = Pair(3, 1),
                    TransferredIn = Pair(1, 0),
                    TransferredOut = Pair(0, 0),
                    Discharged = Pair(2, 0),
                    Died = Pair(0, 0),
                    AtEnd = Pair(14, 3)
                },
                // Сырые коды МКБ без точки — ровно так, как их присылает адаптер.
                // Взрослые: U07.1 1 + J18.9 3 + J06.9 2 + J09 1 + B05 1 + A09 1 + G03 1
                //           + A41 1 + B16 1 + I10 1 + N12 1 = 14.
                // Дети: J06.9 1 + J06 2 = 3.
                Diagnoses = new List<SamsonDiagnosisRow>
                {
                    new() { Mkb = "U07.1", Adults = 1, Children = 0 }, // Covid-19 → U 07.1
                    new() { Mkb = "J18.9", Adults = 3, Children = 0 }, // Пневмония
                    new() { Mkb = "J06.9", Adults = 2, Children = 1 }, // ОРИ
                    new() { Mkb = "J09", Adults = 1, Children = 0 },  // Грипп
                    new() { Mkb = "B05", Adults = 1, Children = 0 },  // Корь
                    new() { Mkb = "A09", Adults = 1, Children = 0 },  // ОКИ
                    new() { Mkb = "G03", Adults = 1, Children = 0 },  // Менингит
                    new() { Mkb = "A41", Adults = 1, Children = 0 },  // Сепсис
                    new() { Mkb = "B16", Adults = 1, Children = 0 },  // Гепатит
                    new() { Mkb = "I10", Adults = 1, Children = 0 },  // Прочие
                    new() { Mkb = "N12", Adults = 1, Children = 0 },  // Прочие
                    new() { Mkb = "J06", Adults = 0, Children = 2 }   // ОРИ (дети)
                },
                Social = new List<SamsonSocialRow>
                {
                    new() { Code = "outRegions", Adults = 1, Children = 0 },
                    new() { Code = "pregnant", Adults = 1, Children = 0 },
                    // Явный ноль: должен записаться как 0 и затереть ручное значение.
                    new() { Code = "forein", Adults = 0, Children = 0 }
                },
                Oxygen = new SamsonOxygen
                {
                    Ivl = Pair(2, 0),
                    Nivl = Pair(1, 0),
                    NivlVpo = Pair(0, 0),
                    NivlMask = Pair(1, 0),
                    FaceMask = Pair(4, 1)
                },
                Care = new SamsonCare
                {
                    Total = 7,
                    Under4OrDisabledChildren = 2
                },
                Warnings = new List<SamsonWarning>()
            };

            return Task.FromResult<SamsonDepartmentReport?>(response);
        }

        private static SamsonPair Pair(int adults, int children)
            => new() { Adults = adults, Children = children };
    }
}
