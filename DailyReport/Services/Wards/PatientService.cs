using DailyReport.Models;
using DailyReport.Models.WardsModels;
using DailyReport.Services.PatientStatuses;
using Microsoft.EntityFrameworkCore;

namespace DailyReport.Services.Wards
{
    /// <summary>
    /// Пациенты палат (разрез 3), перенос V1-сервиса
    /// <c>Services/WardServices/PatientServices.cs</c> на EF-сервис.
    ///
    /// Ключевые отличия от V1:
    /// - связь пациент ↔ палата — по паре (Department, WardNumber), сравнение в памяти
    ///   (<c>OrdinalIgnoreCase</c>): SQLite не приводит регистр кириллицы;
    /// - CRUD возвращает <c>bool/out error</c> для показа сообщений в UI, как в <see cref="WardService"/>;
    /// - <c>Age</c>/<c>AgeMonts</c>/<c>IsDisodered</c> при правке НЕ трогаем: в форме они
    ///   не показываются и не редактируются, остаются как есть в записи;
    /// - <c>HasCaregiver</c> приходит из витрины и меняется отдельным методом: форма
    ///   палат о нём не знает;
    /// - набор статусов (<c>StatusCodes</c>) меняется отдельным методом и импортом;
    ///   форма палат его не затирает;
    /// - отслеживаемый <c>FirstOrDefault</c> + правка полей (конвенция сервисов V2), без
    ///   прикрепления копий через <c>Update</c>.
    ///
    /// Дата попадания в палату задаётся формой (при создании — текущая календарная дата);
    /// сервис сам её не подставляет, но на создании отклоняет пустую.
    /// </summary>
    public class PatientService
    {
        private readonly ApplicationContext _context;
        private readonly PatientStatusCatalog _statuses;

        public PatientService(ApplicationContext context, PatientStatusCatalog statuses)
        {
            _context = context;
            _statuses = statuses;
        }

        /// <summary>Пациенты отделения: сортировка по номеру палаты, затем по Id (как в V1).</summary>
        public List<Patient> GetPatientsByDepartment(int departmentId)
        {
            return _context.Patients
                .AsNoTracking()
                .Where(p => p.Department == departmentId)
                .OrderBy(p => p.WardNumber)
                .ThenBy(p => p.Id)
                .ToList();
        }

        /// <summary>Пациенты палаты отделения (сравнение номера в памяти).</summary>
        public List<Patient> GetPatientsInWard(int departmentId, string wardNumber)
        {
            var number = (wardNumber ?? string.Empty).Trim();

            return GetPatientsByDepartment(departmentId)
                .Where(p => string.Equals((p.WardNumber ?? string.Empty).Trim(), number, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        public Patient? GetPatient(int id)
        {
            return _context.Patients.AsNoTracking().FirstOrDefault(p => p.Id == id);
        }

        /// <summary>
        /// Оформление пациента в палату. Проверяются ФИО, номер палаты, отделение,
        /// дата попадания и наличие самой палаты в отделении.
        /// <paramref name="allowUnplaced"/> — для импорта из витрины МИАС: пациент
        /// может быть без палаты (витрина не отдала место), тогда номер палаты не
        /// требуется и наличие палаты не проверяется. Ручная форма флаг не передаёт.
        /// </summary>
        public bool Add(Patient patient, out string error)
            => Add(patient, allowUnplaced: false, out error);

        public bool Add(Patient patient, bool allowUnplaced, out string error)
        {
            error = string.Empty;

            if (!Validate(patient, allowUnplaced, out error))
            {
                return false;
            }

            patient.Name = patient.Name.Trim();
            patient.WardNumber = (patient.WardNumber ?? string.Empty).Trim();

            // Импорт из витрины МИАС (allowUnplaced) кладёт пациента как есть:
            // витрина может отдать бокс МИС («Бокс 777»), которого нет в нашем
            // справочнике палат. Такой пациент не отклоняется — на доске он попадает
            // в блок «не сопоставленные с Самсоном». Ручная форма флаг не передаёт.
            if (!allowUnplaced
                && !string.IsNullOrEmpty(patient.WardNumber)
                && !WardExists(patient.Department, patient.WardNumber))
            {
                error = $"Палата «{patient.WardNumber}» в этом отделении не найдена.";
                return false;
            }

            _context.Patients.Add(patient);
            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Правка пациента. <c>Age</c>/<c>AgeMonts</c>/<c>IsDisodered</c>/<c>Diet</c>/
        /// <c>FundingType</c>/<c>HasCaregiver</c>/<c>HasPatronage</c>/<c>StatusCodes</c>/
        /// <c>CanLeave</c>/<c>Visit</c> сохраняются исходными — форма палат их не
        /// редактирует (диета, финансирование, уход, статусы и разрешения меняются
        /// отдельными методами). Койка, дата рождения и транспортабельность пишутся
        /// только при <paramref name="allowUnplaced"/> (импорт из витрины МИАС).
        /// </summary>
        public bool Update(Patient patient, out string error)
            => Update(patient, allowUnplaced: false, out error);

        public bool Update(Patient patient, bool allowUnplaced, out string error)
        {
            error = string.Empty;

            if (patient.Id == 0)
            {
                error = "Не выбран пациент.";
                return false;
            }

            if (!Validate(patient, allowUnplaced, out error))
            {
                return false;
            }

            var stored = _context.Patients.FirstOrDefault(p => p.Id == patient.Id);
            if (stored is null)
            {
                error = "Пациент не найден.";
                return false;
            }

            var newNumber = (patient.WardNumber ?? string.Empty).Trim();
            var moved = stored.Department != patient.Department
                || !string.Equals((stored.WardNumber ?? string.Empty).Trim(), newNumber, StringComparison.OrdinalIgnoreCase);

            if (!allowUnplaced && moved && !string.IsNullOrEmpty(newNumber) && !WardExists(patient.Department, newNumber))
            {
                error = $"Палата «{newNumber}» в этом отделении не найдена.";
                return false;
            }

            stored.Name = patient.Name.Trim();
            stored.WardNumber = newNumber;
            stored.Department = patient.Department;
            stored.Male = patient.Male;
            stored.sAge = patient.sAge;
            stored.Diagnos = patient.Diagnos;
            stored.HospitalisationDate = patient.HospitalisationDate;
            stored.HasRash = patient.HasRash;
            stored.HasCareRisk = patient.HasCareRisk;
            stored.IsUntochable = patient.IsUntochable;

            // Данные витрины (койка, дата рождения, транспортабельность) переносит
            // ТОЛЬКО импорт (allowUnplaced): ручная форма палат о них не знает
            // и не должна затирать их при сохранении.
            if (allowUnplaced)
            {
                stored.BedNumber = NormalizeOptional(patient.BedNumber);
                stored.BirthDate = patient.BirthDate;
                stored.Transportability = NormalizeOptional(patient.Transportability);
            }

            _context.SaveChanges();
            return true;
        }

        private static string? NormalizeOptional(string? value)
        {
            var trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        /// <summary>
        /// Назначение диеты пациенту. Отдельный метод специально: форма палат о диете
        /// не знает и передаёт в <see cref="Update"/> объект без неё, поэтому <c>Diet</c>
        /// в <see cref="Update"/> НЕ пишется (иначе сохранение формы затирало бы диету).
        /// <c>null</c> — диета не назначена; значение проверяется по
        /// <see cref="PatientDietCatalog"/>.
        /// </summary>
        public bool SetDiet(int patientId, PatientDiet? diet, out string error)
        {
            error = string.Empty;

            if (diet is { } value && !Enum.IsDefined(value))
            {
                error = "Неизвестная диета.";
                return false;
            }

            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null)
            {
                error = "Пациент не найден.";
                return false;
            }

            if (stored.Diet == diet)
            {
                return true;
            }

            stored.Diet = diet;
            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Тип финансирования пациента (ОМС / бюджет / платно). Отдельный метод по той же
        /// причине, что и <see cref="SetDiet"/>: форму палат это поле не интересует, и
        /// <see cref="Update"/> его не пишет (иначе сохранение формы затирало бы выбор).
        /// <c>null</c> — тип не задан.
        /// </summary>
        public bool SetFundingType(int patientId, FundingType? fundingType, out string error)
        {
            error = string.Empty;

            if (fundingType is { } value && !Enum.IsDefined(value))
            {
                error = "Неизвестный тип финансирования.";
                return false;
            }

            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null)
            {
                error = "Пациент не найден.";
                return false;
            }

            if (stored.FundingType == fundingType)
            {
                return true;
            }

            stored.FundingType = fundingType;
            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Набор статусов пациента (коды из секции <c>PatientStatuses</c>). Отдельный
        /// метод по той же причине, что и <see cref="SetDiet"/>: форма палат о поле
        /// не знает и не должна затирать его при сохранении. Пустой набор — статусов нет.
        /// Неизвестный код отклоняется, чтобы в БД не попадали опечатки.
        /// </summary>
        public bool SetStatuses(
            int patientId,
            IEnumerable<string>? codes,
            out string error)
        {
            error = string.Empty;

            if (!_statuses.TryNormalizeSelection(codes, out var normalized, out var unknownCode))
            {
                error = $"Неизвестный статус пациента: «{unknownCode}».";
                return false;
            }

            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null)
            {
                error = "Пациент не найден.";
                return false;
            }

            if (stored.StatusCodes.SequenceEqual(normalized, StringComparer.Ordinal))
            {
                return true;
            }

            stored.StatusCodes = normalized;
            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Статусы из витрины МИАС: витринные коды заменяются присланными,
        /// ручные (уход, военный, инвалид) сохраняются. <c>null</c> — витрина статусов
        /// не отдала, ничего не меняем. Так снятый в витрине статус корректно снимается,
        /// а ручные пометки не теряются.
        /// </summary>
        public bool ImportStatuses(int patientId, IEnumerable<string>? vitrinaCodes)
        {
            if (vitrinaCodes is null)
            {
                return true;
            }

            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null)
            {
                return false;
            }

            var merged = _statuses.MergeForImport(stored.StatusCodes, vitrinaCodes);
            if (stored.StatusCodes.SequenceEqual(merged, StringComparer.Ordinal))
            {
                return true;
            }

            stored.StatusCodes = merged;
            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Признак ухаживающего (<c>needs_care</c> в витрине МИАС). Сохраняется
        /// всегда, но на питание больше не влияет: порцию ухаживающего даёт только
        /// патронаж (<see cref="SetHasPatronage"/>). Отдельный метод по той же
        /// причине, что и <see cref="SetDiet"/>: форма палат о поле не знает.
        /// </summary>
        public bool SetHasCaregiver(int patientId, bool hasCaregiver)
        {
            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null || stored.HasCaregiver == hasCaregiver)
            {
                return stored is not null;
            }

            stored.HasCaregiver = hasCaregiver;
            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Патронаж (<c>patronage</c> в витрине МИАС) — единственный признак, по
        /// которому ухаживающий получает питание. Отдельный метод, чтобы форма
        /// палат не затирала значение при сохранении.
        /// </summary>
        public bool SetHasPatronage(int patientId, bool hasPatronage)
        {
            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null || stored.HasPatronage == hasPatronage)
            {
                return stored is not null;
            }

            stored.HasPatronage = hasPatronage;
            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Личность ухаживающего из витрины: id и ФИО. Нужна только для проверки
        /// «этот ухаживающий уже учтён по другому ребёнку?»; на расчёт порционника
        /// не влияет. <c>null</c> — витрина не заполнила.
        /// </summary>
        public bool SetCaregiverIdentity(int patientId, int? clientId, string? name)
        {
            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null)
            {
                return false;
            }

            var normalized = string.IsNullOrWhiteSpace(name) ? null : name.Trim();

            if (stored.CaregiverClientId == clientId && stored.CaregiverName == normalized)
            {
                return true;
            }

            stored.CaregiverClientId = clientId;
            stored.CaregiverName = normalized;
            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Разрешения пациента: выход из отделения и посещения. Отдельный метод по той же
        /// причине, что и <see cref="SetDiet"/>: форма палат об этих полях не знает и
        /// передаёт в <see cref="Update"/> объект с их значениями по умолчанию, поэтому
        /// <see cref="Update"/> их НЕ пишет (иначе сохранение формы сбрасывало бы запрет).
        /// <c>null</c> — поле не менять.
        /// </summary>
        public bool SetAccess(int patientId, bool? canLeave, PatientVisit? visit, out string error)
        {
            error = string.Empty;

            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null)
            {
                error = "Пациент не найден.";
                return false;
            }

            var changed = false;

            if (canLeave is bool leave && stored.CanLeave != leave)
            {
                stored.CanLeave = leave;
                changed = true;
            }

            if (visit is PatientVisit value && stored.Visit != value)
            {
                stored.Visit = value;
                changed = true;
            }

            if (changed)
            {
                _context.SaveChanges();
            }

            return true;
        }

        /// <summary>Удаление пациента (подтверждение — на стороне UI, как в V1).</summary>
        public bool Delete(int id, out string error)
        {
            error = string.Empty;

            var stored = _context.Patients.FirstOrDefault(p => p.Id == id);
            if (stored is null)
            {
                error = "Пациент не найден.";
                return false;
            }

            _context.Patients.Remove(stored);
            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Перенос пациента в другую палату того же отделения (drag-n-drop): меняется только
        /// <c>WardNumber</c>, <c>Department</c> не меняется. Перенос в закрытую/полную палату
        /// здесь НЕ запрещён — решение об этом принимает UI (с подтверждением).
        /// </summary>
        public bool MoveToWard(int patientId, string wardNumber, out string error)
        {
            error = string.Empty;
            wardNumber = (wardNumber ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(wardNumber))
            {
                error = "Укажите номер палаты.";
                return false;
            }

            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null)
            {
                error = "Пациент не найден.";
                return false;
            }

            if (!WardExists(stored.Department, wardNumber))
            {
                error = $"Палата «{wardNumber}» в этом отделении не найдена.";
                return false;
            }

            stored.WardNumber = wardNumber;
            _context.SaveChanges();
            return true;
        }

        private static bool Validate(Patient patient, bool allowUnplaced, out string error)
        {
            if (string.IsNullOrWhiteSpace(patient.Name))
            {
                error = "Укажите ФИО пациента.";
                return false;
            }

            if (!allowUnplaced && string.IsNullOrWhiteSpace(patient.WardNumber))
            {
                error = "Укажите номер палаты.";
                return false;
            }

            if (patient.Department <= 0)
            {
                error = "Не выбрано отделение.";
                return false;
            }

            if (patient.HospitalisationDate == default)
            {
                error = "Укажите дату попадания в палату.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <summary>Есть ли в отделении палата с таким номером (без учёта регистра и пробелов).</summary>
        private bool WardExists(int departmentId, string wardNumber)
        {
            var numbers = _context.Wards
                .AsNoTracking()
                .Where(w => w.Department == departmentId)
                .Select(w => w.Number)
                .ToList();

            return numbers.Any(n => string.Equals((n ?? string.Empty).Trim(), wardNumber, StringComparison.OrdinalIgnoreCase));
        }
    }
}
