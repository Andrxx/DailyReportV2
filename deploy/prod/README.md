# Секреты продакшена: установка файла окружения

Здесь лежит всё, что нужно, чтобы при следующем подключении к серверу прода
(внутри больницы) положить пароли в защищённый файл, а не в `appsettings.json`,
не в командную строку и не в git.

**Статус: комплект подготовлен, на сервере ещё НЕ установлен.**

## Что за файл и почему так

Приложение читает конфигурацию ASP.NET Core из нескольких источников; переменные
окружения перекрывают `appsettings.json`. Поэтому реальные значения лежат в

```text
/etc/dailyreport/dailyreport.env     root:root, 0600
```

а служба systemd подключает его строкой

```ini
EnvironmentFile=/etc/dailyreport/dailyreport.env
```

systemd читает файл сам (PID 1, от root) и передаёт переменные процессу. Значит,
сам файл не должен быть доступен пользователю службы, и `chown` на `dailyreport`
делать не нужно: 600 root:root — правильно.

Содержимое (ключи):

| Ключ | Назначение |
|---|---|
| `Samson__Transport` | `Postgres` — читать витрину МИАС |
| `Samson__ConnectionString` | строка подключения к витрине (read-only роль) |
| `Security__PastReportPassword` | пароль доступа к сводкам за прошлые сутки |
| `ConnectionStrings__localDb` | необязательно: абсолютный путь к `departments.db` |

## Состав папки

| Файл | Что делает |
|---|---|
| `dailyreport.env.example` | шаблон с заглушками `<...>` |
| `build-env.ps1` | собирает env-файл на Windows из HKCU-переменной |
| `install-secrets.sh` | ставит файл, добавляет drop-in, перезапускает службу |
| `verify-secrets.sh` | проверяет права и что процесс видит ключи (без вывода значений) |
| `dailyreport.service.example` | шаблон unit-файла, если службы ещё нет |

## Шаг 1. Собрать файл на рабочей машине

Вариант А — из уже известной строки подключения (она лежит в пользовательской
переменной `Samson__ConnectionString`):

```powershell
powershell -ExecutionPolicy Bypass -File C:\repository\DailyReportV2\deploy\prod\build-env.ps1
```

Скрипт возьмёт строку подключения из HKCU и спросит пароль прошлых суток
(ввод не отображается). Результат по умолчанию:

```text
%TEMP%\opencode\dailyreport.env
```

Вариант Б — вручную:

```powershell
New-Item -ItemType Directory -Force "$env:TEMP\opencode" | Out-Null
Copy-Item deploy\prod\dailyreport.env.example "$env:TEMP\opencode\dailyreport.env"
notepad "$env:TEMP\opencode\dailyreport.env"
```

Замените `<MIAS_HOST>`, `<MIAS_DB>`, `<MIAS_USER>`, `<MIAS_PASSWORD>`,
`<PAST_REPORT_PASSWORD>`. Файл **не** коммитить: `/deploy/prod/*.env` уже в
`.gitignore`.

Правила формата systemd:

- значения в двойных кавычках;
- `#` в конце строки — не комментарий, только целая строка;
- `$` не раскрывается;
- обратный слэш внутри кавычек удваивается (`\\`);
- кавычка `"` внутри значения: systemd понимает `\"`, но `build-env.ps1`
  такие значения отклоняет — при необходимости экранируйте вручную.

## Шаг 2. Перенести на сервер

На сервере нужны и скрипты, и готовый env-файл:

```powershell
scp -r C:\repository\DailyReportV2\deploy\prod <user>@<server>:/tmp/
scp "$env:TEMP\opencode\dailyreport.env" <user>@<server>:/tmp/prod/dailyreport.env
```

Если `scp` нет — перенесите папку `deploy\prod` любым способом, а env-файл
создайте на сервере через `sudo nano /tmp/prod/dailyreport.env`.

## Шаг 3. Установить

Сначала узнайте имя службы, если оно не `dailyreport`:

```bash
systemctl list-units --type=service --all | grep -i daily
```

Установка:

```bash
cd /tmp/prod
sudo bash install-secrets.sh --source ./dailyreport.env \
     --service dailyreport --restart
```

Что произойдёт:

1. Проверка, что не осталось заглушек `<...>` и все три ключа заполнены.
2. Прежний файл (если был) сохраняется как
   `/etc/dailyreport/dailyreport.env.bak.<дата>`.
3. Новый файл кладётся с правами `600 root:root`.
4. Создаётся drop-in
   `/etc/systemd/system/dailyreport.service.d/10-secrets.conf`
   с `EnvironmentFile=/etc/dailyreport/dailyreport.env`.
5. `systemctl daemon-reload`.
6. С `--restart` служба перезапускается и проверяется, что она активна.

Временную копию пока не удаляйте — она понадобится для проверки (шаг 5).

## Шаг 4. Проверить

```bash
cd /tmp/prod
sudo bash verify-secrets.sh dailyreport
```

Ожидается `ИТОГ: всё в порядке`. Скрипт не печатает значения — только имена
ключей и факт, что процесс службы их видит.

Дополнительно:

```bash
systemctl status dailyreport --no-pager
journalctl -u dailyreport -n 50 --no-pager
```

В интерфейсе:

- полоса обновления на «Пациентах (Самсон)» показывает «Данные на …»;
- на странице отделения открывается сводка за прошлые сутки по паролю.

## Шаг 5. Удалить временные файлы

```bash
shred -u /tmp/prod/dailyreport.env 2>/dev/null \
    || rm -f /tmp/prod/dailyreport.env
rm -rf /tmp/prod
```

Локальную копию `%TEMP%\opencode\dailyreport.env` тоже удалите.

## Если приложение запускается НЕ под systemd

Сейчас это единственный существенный неизвестный пункт: имя unit-файла и способ
запуска на сервере надо подтвердить на месте.

Если вдруг окажется, что сервер под Windows (маловероятно: прод — Linux-KVM, это
подтверждено `/proc/cpuinfo` при разборе .NET 11), systemd-вариант не
применяется и нужен отдельный способ передачи переменных (IIS/Windows-служба).
Сам env-файл в этом случае бесполезен.

Если службы нет (запуск через `nohup`, `screen`, `tmux`), лучший вариант —
один раз оформить её по шаблону `dailyreport.service.example`:

```bash
sudo useradd --system --home /opt/dailyreport --shell /usr/sbin/nologin dailyreport
sudo chown -R dailyreport:dailyreport /opt/dailyreport

sudo cp dailyreport.service.example /etc/systemd/system/dailyreport.service
sudo nano /etc/systemd/system/dailyreport.service   # пути, порт, имя пользователя
sudo systemctl daemon-reload
sudo systemctl enable --now dailyreport
```

После этого — шаги 3–4 как обычно.

Если менять способ запуска нельзя, переменные нужно передать процессу вручную.
Учтите: `source /etc/dailyreport/dailyreport.env` в shell раскрывает `$` и
обрабатывает кавычки иначе, чем systemd. Надёжнее не `source`, а передать
значения через окружение запуска вашего супервизора (systemd — лучший вариант).

## Если в unit остались старые секреты

Проверьте:

```bash
sudo systemctl cat dailyreport | grep -n 'Environment=.*Samson__\|Environment=.*Security__'
```

`Environment=` применяется **после** `EnvironmentFile=` и перекрывает файл.
Такие строки надо убрать:

```bash
sudo systemctl edit dailyreport
```

(в редакторе удалить `Environment=` с секретами, сохранить) и перезапустить
службу. `verify-secrets.sh` предупреждает об этом отдельным `FAIL`.

Секрет может быть и вне unit: `/etc/environment`, `~/.profile` пользователя
службы, строка `ExecStart=env ...`. После переноса их тоже нужно убрать.

Не запускайте `systemctl show -p Environment <unit>` для проверки: он печатает
значения открытым текстом. Для проверки есть `verify-secrets.sh` — он выводит
только имена ключей.

## Рекомендуемая роль в PostgreSQL (витрина)

Сейчас в строке может стоять `postgres` — суперпользователь. Для приложения это
избыточно. На стороне витрины (если есть доступ администратора БД):

```sql
CREATE ROLE dailyreport_ro LOGIN PASSWORD '<пароль>';
GRANT CONNECT ON DATABASE <MIAS_DB> TO dailyreport_ro;
GRANT USAGE ON SCHEMA public TO dailyreport_ro;
GRANT SELECT ON public.fact_active_movement, public.load_tracking TO dailyreport_ro;
```

Дополнительно: ограничить в `pg_hba.conf` доступ IP сервера приложения; по
возможности включить TLS (`SSL Mode=Require` минимум).

## Ротация и откат

Ротация пароля:

1. сменить пароль роли в PostgreSQL;
2. обновить `Samson__ConnectionString` в env-файле (или заново собрать его);
3. `sudo systemctl restart dailyreport`;
4. `sudo bash verify-secrets.sh dailyreport`.

Откат к прежнему файлу:

```bash
sudo ls -1 /etc/dailyreport/dailyreport.env.bak.*
sudo cp -a /etc/dailyreport/dailyreport.env.bak.<дата> /etc/dailyreport/dailyreport.env
sudo chown root:root /etc/dailyreport/dailyreport.env
sudo chmod 600 /etc/dailyreport/dailyreport.env
sudo systemctl restart dailyreport
```

Полное удаление секретов из службы:

```bash
sudo rm -f /etc/systemd/system/dailyreport.service.d/10-secrets.conf
sudo systemctl daemon-reload
sudo systemctl restart dailyreport
```

(приложение после этого не сможет читать витрину и откроет прошлые сутки только
если пароль задан где-то ещё).

## Правила, чтобы не наступить на грабли

- Реальный пароль — только в `/etc/dailyreport/dailyreport.env` (600 root:root)
  и в менеджере паролей. Не в git, не в `appsettings.json`, не в publish-папке.
- Не передавать секрет аргументом командной строки: он виден в `ps` и в истории
  shell.
- В `appsettings.json` держать `"ConnectionString": ""` и пустой
  `"PastReportPassword"`. Сейчас там ещё стоит `12345` — это значение нужно
  убрать, когда пароль будет перенесён в env (на рабочей машине задать
  `Security__PastReportPassword` в HKCU).
- `AGENTS.md` в git не хранится (он в `.gitignore`), но и в нём реальные пароли
  писать не нужно.
- Файл `%TEMP%\opencode\dailyreport.env` после переноса удалить.
