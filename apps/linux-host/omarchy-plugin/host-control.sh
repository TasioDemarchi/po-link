#!/usr/bin/env bash
# Narrow, local-only interface between the Omarchy widget and the installed host.
set -euo pipefail
unit=po-link-host.service
host="$HOME/.local/lib/po-link/po-link-host"
socket="$XDG_RUNTIME_DIR/po-link/control.sock"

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
            activating|deactivating|reloading) printf 'transition\n' ;;
            *) printf 'error\n' ;;
        esac ;;
    start|stop)
        timeout 75s systemctl --user "$1" "$unit" >/dev/null 2>&1 ;;
    revoke)
        response=$(timeout 10s "$host" --socket "$socket" --local pair_revoke 2>/dev/null)
        jq -e '.version == 1 and .type == "revoked"' <<<"$response" >/dev/null 2>&1 ;;
    *) exit 2 ;;
esac
