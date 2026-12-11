#!/usr/bin/env bash
#
# Установка файла секретов DailyReport на прод-сервер (systemd).
#
# Что делает:
#   1) проверяет, что в файле заполнены все значения и нет заглушек <...>;
#   2) кладёт файл в /etc/dailyreport/dailyreport.env (root:root, 0600);
#   3) добавляет drop-in службе: EnvironmentFile=/etc/dailyreport/dailyreport.env;
#   4) по флагу --restart перезапускает службу и проверяет, что она поднялась.
#
# Пример:
#   sudo bash install-secrets.sh --source /tmp/prod/dailyreport.env \
#        --service dailyreport --restart
#
# Если служба называется иначе — укажите её имя в --service.
# Если systemd нет — запустите без --service: файл будет установлен,
# а как его читать процессом — см. deploy/prod/README.md.

set -euo pipefail

APP_NAME="dailyreport"
ENV_DIR="${ENV_DIR:-/etc/dailyreport}"
ENV_FILE="${ENV_DIR}/${APP_NAME}.env"
SOURCE=""
SERVICE=""
RESTART=0

die() {
    echo "ОШИБКА: $*" >&2
    exit 1
}

usage() {
    cat <<'USAGE'
Использование:
  sudo bash install-secrets.sh --source <файл.env> [--service <имя>] [--restart]

Параметры:
  --source <файл>   заполненный env-файл (по умолчанию ./dailyreport.env)
  --service <имя>   имя systemd-службы (например, dailyreport)
  --restart         перезапустить службу после установки (нужен --service)
  --env-dir <путь>  каталог установки (по умолчанию /etc/dailyreport)
  -h, --help        эта справка
USAGE
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --source)
            [[ $# -ge 2 ]] || die "--source требует путь к файлу"
            SOURCE="$2"; shift 2 ;;
        --service)
            [[ $# -ge 2 ]] || die "--service требует имя службы"
            SERVICE="$2"; shift 2 ;;
        --env-dir)
            [[ $# -ge 2 ]] || die "--env-dir требует путь"
            ENV_DIR="$2"
            ENV_FILE="${ENV_DIR}/${APP_NAME}.env"
            shift 2 ;;
        --restart)
            RESTART=1; shift ;;
        -h|--help)
            usage; exit 0 ;;
        *)
            die "неизвестный аргумент: $1 (см. --help)" ;;
    esac
done

[[ "${EUID}" -eq 0 ]] || die "запускайте от root: sudo bash $0 ..."
SERVICE="${SERVICE%.service}"
[[ -n "$SOURCE" ]] || SOURCE="./${APP_NAME}.env"
[[ -f "$SOURCE" ]] || die "файл не найден: $SOURCE"

# --- 1. Проверка содержимого -------------------------------------------------
if grep -nE '<[A-Za-z0-9_]+>' "$SOURCE" >/dev/null 2>&1; then
    echo "В файле остались незаполненные заглушки:" >&2
    grep -nE '<[A-Za-z0-9_]+>' "$SOURCE" \
        | sed -E 's/^([0-9]+):([^=]*)=.*/  строка \1: \2 = <...>/' >&2
    die "заполните файл полностью и повторите"
fi

check_key() {
    local key="$1"
    grep -qE "^[[:space:]]*${key}=" "$SOURCE" \
        || die "в файле нет ключа ${key}"
    if grep -qE "^[[:space:]]*${key}=([\"']{2})?[[:space:]]*$" "$SOURCE"; then
        die "ключ ${key} пуст"
    fi
}

check_key "Samson__Transport"
check_key "Samson__ConnectionString"
check_key "Security__PastReportPassword"

if [[ -n "$SERVICE" ]]; then
    systemctl cat "$SERVICE" >/dev/null 2>&1 \
        || die "systemd-служба «$SERVICE» не найдена (проверьте имя)"
fi

# --- 2. Установка файла ------------------------------------------------------
install -d -m 0750 -o root -g root "$ENV_DIR"

if [[ -f "$ENV_FILE" ]]; then
    backup="${ENV_FILE}.bak.$(date +%Y%m%d-%H%M%S)"
    cp -a "$ENV_FILE" "$backup"
    chmod 0600 "$backup"
    chown root:root "$backup"
    echo "Прежний файл сохранён: $backup"
fi

install -m 0600 -o root -g root "$SOURCE" "$ENV_FILE"
echo "Установлен: $ENV_FILE ($(stat -c '%a %U:%G' "$ENV_FILE"))"

# --- 3. systemd --------------------------------------------------------------
if [[ -n "$SERVICE" ]]; then
    dropin_dir="/etc/systemd/system/${SERVICE}.service.d"
    install -d -m 0755 "$dropin_dir"
    dropin="${dropin_dir}/10-secrets.conf"

    cat > "$dropin" <<EOF
# Установлено install-secrets.sh $(date -u +%Y-%m-%dT%H:%M:%SZ)
[Service]
EnvironmentFile=${ENV_FILE}
EOF
    chmod 0644 "$dropin"
    echo "Drop-in: $dropin"

    if systemctl cat "$SERVICE" 2>/dev/null \
        | grep -qE '^[[:space:]]*Environment=.*(Samson__|Security__PastReportPassword)'; then
        echo >&2
        echo "ВНИМАНИЕ: в unit-файле есть Environment= с секретами." >&2
        echo "Они применяются ПОСЛЕ EnvironmentFile и перекроют его." >&2
        echo "Уберите секреты из unit (systemctl edit), оставьте только файл." >&2
        echo >&2
    fi

    systemctl daemon-reload

    if [[ "$RESTART" -eq 1 ]]; then
        systemctl restart "$SERVICE"
        sleep 2
        if ! systemctl is-active --quiet "$SERVICE"; then
            journalctl -u "$SERVICE" -n 40 --no-pager >&2 || true
            die "служба «$SERVICE» не запустилась"
        fi
        echo "Служба «$SERVICE» перезапущена."
    else
        echo
        echo "Файл применён, но служба ещё работает со старым окружением."
        echo "Перезапустите её: systemctl restart $SERVICE"
    fi
fi

echo
echo "Готово. Проверка: sudo bash verify-secrets.sh${SERVICE:+ $SERVICE}"
