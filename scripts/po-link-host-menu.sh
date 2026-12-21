#!/usr/bin/env bash
# Local terminal interface for the installed po-link host.
set -u
host="$HOME/.local/lib/po-link/po-link-host"
socket="$XDG_RUNTIME_DIR/po-link/control.sock"
unit=po-link-host.service

start_service() {
    systemctl --user start "$unit" || return 1
    for ((attempt=0; attempt<20; attempt++)); do
        if [[ -S $socket ]]; then return 0; fi
        sleep 0.25
    done
    printf 'El servicio no está listo. Consultá su estado con systemctl --user status %s.\n' "$unit" >&2
    return 1
}

while true; do
    printf '\npo-link · Omarchy\n\n'
    if systemctl --user is-active --quiet "$unit"; then
        printf 'Servicio: activo\n'
        "$host" --socket "$socket" --local pair_status
    else
        printf 'Servicio: detenido\n'
    fi
    printf '\n1. Iniciar servicio\n2. Vincular Windows\n3. Revocar vínculo\n4. Detener servicio\n0. Salir\n\n'
    read -r -p 'Elegí una opción: ' action || exit 0
    case "$action" in
        1) start_service ;;
        2)
            if start_service; then
                printf '\nAbrí po-link en Windows y solicitá el vínculo. Autorizá la notificación que aparezca en Omarchy.\n'
                printf 'Para una instalación nueva sin inscripción, consultá el procedimiento de instalación segura.\n'
            fi ;;
        3)
            read -r -p '¿Revocar el dispositivo vinculado? [s/N] ' confirm || exit 0
            if [[ $confirm == [sS] ]]; then
                "$host" --socket "$socket" --local pair_revoke
            fi ;;
        4) systemctl --user stop "$unit" ;;
        0) exit 0 ;;
        *) printf 'Opción inválida.\n' ;;
    esac
    read -r -p 'Presioná Enter para continuar.' _ || exit 0
done
