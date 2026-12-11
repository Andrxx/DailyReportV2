#!/usr/bin/env bash
#
# Проверка установленного файла секретов и того, что служба его видит.
# Значения НЕ печатаются — только имена ключей и факт наличия.
#
# Использование:
#   sudo bash verify-secrets.sh [имя-службы] [путь-к-env]
#
# По умолчанию: /etc/dailyreport/dailyreport.env

set -euo pipefail

SERVICE="${1:-}"
ENV_FILE="${2:-/etc/dailyreport/dailyreport.env}"
fail=0

ok()  { echo "OK   $*"; }
bad() { echo "FAIL $*"; fail=1; }

KEYS=("Samson__Transport" "Samson__ConnectionString" "Security__PastReportPassword")

[[ "${EUID}" -eq 0 ]] || { echo "Запускайте от root: sudo bash $0" >&2; exit 2; }

echo "== Файл =="
if [[ -f "$ENV_FILE" ]]; then
    ok "есть: $ENV_FILE"
    perms="$(stat -c '%a %U:%G' "$ENV_FILE")"
    if [[ "$perms" == "600 root:root" ]]; then
        ok "права: $perms"
    else
        bad "права: $perms (нужно 600 root:root)"
    fi
    if grep -qE '<[A-Za-z0-9_]+>' "$ENV_FILE"; then
        bad "остались заглушки <...>"
    else
        ok "заглушек нет"
    fi
    for key in "${KEYS[@]}"; do
        if ! grep -qE "^[[:space:]]*${key}=" "$ENV_FILE"; then
            bad "нет ключа $key"
        elif grep -qE "^[[:space:]]*${key}=([\"']{2})?[[:space:]]*$" "$ENV_FILE"; then
            bad "$key пуст"
        else
            ok "$key задан"
        fi
    done
else
    bad "нет файла: $ENV_FILE"
fi

if [[ -n "$SERVICE" ]]; then
    echo
    echo "== Служба: $SERVICE =="

    if systemctl cat "$SERVICE" >/dev/null 2>&1; then
        ok "unit найден"
    else
        bad "unit не найден"
    fi

    if systemctl cat "$SERVICE" 2>/dev/null \
        | grep -qE '^[[:space:]]*Environment=.*(Samson__|Security__PastReportPassword)'; then
        bad "в unit есть inline Environment= с секретами (перекрывает EnvironmentFile)"
    else
        ok "inline-секретов в unit нет"
    fi

    if systemctl show "$SERVICE" -p EnvironmentFiles --value 2>/dev/null \
        | grep -q "$ENV_FILE"; then
        ok "EnvironmentFile подключён"
    else
        echo "INFO свойство EnvironmentFiles не показывает $ENV_FILE — проверьте drop-in:"
        echo "     systemctl cat $SERVICE"
    fi

    pid="$(systemctl show -p MainPID --value "$SERVICE" 2>/dev/null || echo 0)"
    if [[ "$pid" =~ ^[0-9]+$ ]] && [[ "$pid" -gt 0 ]]; then
        if [[ -r "/proc/$pid/environ" ]]; then
            proc_keys="$(tr '\0' '\n' < "/proc/$pid/environ" | cut -d= -f1)"
            for key in "${KEYS[@]}"; do
                if grep -qx "$key" <<<"$proc_keys"; then
                    ok "процесс видит $key"
                else
                    bad "процесс НЕ видит $key (служба не перезапущена?)"
                fi
            done
        else
            bad "нет доступа к /proc/$pid/environ"
        fi
    else
        bad "служба не запущена (MainPID=$pid)"
    fi
fi

echo
if [[ "$fail" -eq 0 ]]; then
    echo "ИТОГ: всё в порядке"
else
    echo "ИТОГ: есть проблемы"
    exit 1
fi
