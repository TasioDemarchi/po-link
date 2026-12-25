#!/usr/bin/env bash
# Narrow, local-only interface between the Omarchy widget and the installed host.
set -euo pipefail
unit=po-link-host.service
host="$HOME/.local/lib/po-link/po-link-host"
socket="$XDG_RUNTIME_DIR/po-link/control.sock"
state_dir="${XDG_STATE_HOME:-$HOME/.local/state}/po-link"
hidden="$state_dir/discovery-hidden"

case "${1:-}" in
    status)
        state=$(timeout 5s systemctl --user show "$unit" --property=ActiveState --value 2>/dev/null) || state=failed
        case "$state" in
            active)
                if response=$(timeout 6s "$host" --socket "$socket" --local pair_status 2>/dev/null) &&
                    result=$(jq -er 'if .version == 1 and .type == "pair_status" and (.linked | type) == "boolean" then if .linked then "linked" else "ready" end else error("invalid status") end' <<<"$response" 2>/dev/null); then
                    printf '%s\n' "$result"
                else
                    printf 'unavailable\n'
                fi ;;
            inactive) printf 'stopped\n' ;;
            activating)
                substate=$(timeout 5s systemctl --user show "$unit" --property=SubState --value 2>/dev/null) || substate=
                if [[ $substate == auto-restart ]]; then printf 'waiting\n'; else printf 'transition\n'; fi ;;
            deactivating|reloading) printf 'transition\n' ;;
            *) printf 'error\n' ;;
        esac ;;
    publication)
        [[ -d "$state_dir" && ! -L "$state_dir" && -O "$state_dir" ]]
        if [[ -e "$hidden" || -L "$hidden" ]]; then printf 'hidden\n'; else printf 'published\n'; fi ;;
    publish|hide)
        [[ -d "$state_dir" && ! -L "$state_dir" && -O "$state_dir" ]]
        if [[ $1 == publish ]]; then
            rm -f -- "$hidden"
        elif [[ ! -e "$hidden" && ! -L "$hidden" ]]; then
            (umask 077; set -C; : > "$hidden")
        fi ;;
    clipboard-status)
        response=$(timeout 6s "$host" --socket "$socket" --local clipboard_status 2>/dev/null)
        jq -er 'if .version == 1 and .type == "clipboard_status" and (.enabled | type) == "boolean" then if .enabled then "clipboard-on" else "clipboard-off" end else error("invalid status") end' <<<"$response" ;;
    clipboard-enable|clipboard-disable)
        command=${1//-/_}
        response=$(timeout 10s "$host" --socket "$socket" --local "$command" 2>/dev/null)
        jq -e --arg expected "${command}d" '.version == 1 and .type == $expected' <<<"$response" >/dev/null 2>&1 ;;
    clipboard-files-status)
        response=$(timeout 6s "$host" --socket "$socket" --local clipboard_files_status 2>/dev/null)
        jq -er 'if .version == 1 and .type == "clipboard_files_status" and (.enabled | type) == "boolean" and (.state | IN("idle", "sending", "receiving", "ready", "sent", "cancelled", "capacity", "rejected", "invalid_selection", "error")) and (.total | type) == "number" and (.transferred | type) == "number" and .total >= 0 and .total <= 1073741824 and .transferred >= 0 and .transferred <= .total then [(if .enabled then "files-on" else "files-off" end), .state, (if .total > 0 then (100 * .transferred / .total | floor) else 0 end | tostring)] | join("|") else error("invalid files status") end' <<<"$response" ;;
    clipboard-files-enable|clipboard-files-disable|clipboard-files-cancel)
        command=${1//-/_}
        expected="${command}d"
        if [[ $command == clipboard_files_cancel ]]; then expected=clipboard_files_cancelled; fi
        response=$(timeout 10s "$host" --socket "$socket" --local "$command" 2>/dev/null)
        jq -e --arg expected "$expected" '.version == 1 and .type == $expected' <<<"$response" >/dev/null 2>&1 ;;
    start|stop)
        timeout 75s systemctl --user "$1" "$unit" >/dev/null 2>&1 ;;
    revoke)
        response=$(timeout 10s "$host" --socket "$socket" --local pair_revoke 2>/dev/null)
        jq -e '.version == 1 and .type == "revoked"' <<<"$response" >/dev/null 2>&1 ;;
    *) exit 2 ;;
esac
