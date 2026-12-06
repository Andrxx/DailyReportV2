using DailyReport.Models;
using DailyReport.Models.WardsModels;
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
    /// - отслеживаемый <c>FirstOrDefault</c> + правка полей (конвенция сервисов V2), без
    ///   прикрепления копий через <c>Update</c>.
    ///
    /// Дата попадания в палату задаётся формой (при создании — текущая календарная дата);
    /// сервис сам её не подставляет, но на создании отклоняет пустую.
    /// </summary>
    public class PatientService
    {
        private readonly ApplicationContext _context;

        public PatientService(ApplicationContext context)
        {
            _context = context;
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
        /// <paramref name="allowUnplaced"/> — для импорта из витрины «Самсона»: пациент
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

            // Импорт из витрины «Самсона» (allowUnplaced) кладёт пациента как есть:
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
        /// <c>FundingType</c>/<c>CanLeave</c>/<c>CanVisit</c> сохраняются исходными —
        /// форма палат их не редактирует (стол, финансирование и разрешения меняются
        /// отдельными методами).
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

            _context.SaveChanges();
            return true;
        }

        /// <summary>
        /// Назначение стола (диеты) пациенту. Отдельный метод специально: форма палат о столе
        /// не знает и передаёт в <see cref="Update"/> объект без него, поэтому <c>Diet</c>
        /// в <see cref="Update"/> НЕ пишется (иначе сохранение формы затирало бы стол).
        /// <c>null</c> — стол не назначен; допустимый диапазон 1–15 проверяет документ,
        /// здесь отклоняются только отрицательные значения.
        /// </summary>
        public bool SetDiet(int patientId, int? diet, out string error)
        {
            error = string.Empty;

            if (diet is <= 0)
            {
                error = "Стол должен быть положительным числом.";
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
        /// Разрешения пациента: выход из отделения и посещение. Отдельный метод по той же
        /// причине, что и <see cref="SetDiet"/>: форма палат об этих полях не знает и
        /// передаёт в <see cref="Update"/> объект с их значениями по умолчанию, поэтому
        /// <see cref="Update"/> их НЕ пишет (иначе сохранение формы сбрасывало бы запрет).
        /// <c>null</c> — поле не менять.
        /// </summary>
        public bool SetAccess(int patientId, bool? canLeave, bool? canVisit, out string error)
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

            if (canVisit is bool visit && stored.CanVisit != visit)
            {
                stored.CanVisit = visit;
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
