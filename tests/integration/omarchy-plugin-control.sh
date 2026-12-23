#!/usr/bin/env bash
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
control="$repo/apps/linux-host/omarchy-plugin/host-control.sh"
fixture=$(mktemp -d)
trap 'find "$fixture" -depth -type f -delete; find "$fixture" -depth -type d -empty -delete' EXIT
export HOME="$fixture/home"
export XDG_RUNTIME_DIR="$fixture/runtime"
export XDG_STATE_HOME="$fixture/state"
export PATH="$fixture/bin:$PATH"
mkdir -p "$HOME/.local/lib/po-link" "$XDG_RUNTIME_DIR" "$fixture/bin" "$XDG_STATE_HOME/po-link"
cat > "$fixture/bin/systemctl" <<'MOCK'
#!/usr/bin/env bash
case "$2" in
  show) printf '%s\n' "$MOCK_STATE" ;;
  start|stop) printf '%s\n' "$2" > "$XDG_RUNTIME_DIR/action" ;;
  *) exit 2 ;;
esac
MOCK
cat > "$HOME/.local/lib/po-link/po-link-host" <<'MOCK'
#!/usr/bin/env bash
case "$4" in
  pair_status) printf '%s\n' "$MOCK_STATUS" ;;
  clipboard_status) printf '%s\n' "$MOCK_STATUS" ;;
  clipboard_enable) printf '{"version":1,"type":"clipboard_enabled"}\n' ;;
  clipboard_disable) printf '{"version":1,"type":"clipboard_disabled"}\n' ;;
  pair_revoke) printf '{"version":1,"type":"revoked"}\n' ;;
  *) exit 2 ;;
esac
MOCK
chmod +x "$fixture/bin/systemctl" "$HOME/.local/lib/po-link/po-link-host"
export MOCK_STATE=inactive MOCK_STATUS=''
[[ $("$control" status) == stopped ]]
MOCK_STATE=active MOCK_STATUS='{"version":1,"type":"pair_status","linked":false}'
[[ $("$control" status) == ready ]]
MOCK_STATUS='{"version":1,"type":"pair_status","linked":true}'
[[ $("$control" status) == linked ]]
MOCK_STATUS='{"version":1,"type":"pair_status","linked":"<img src=\"https://invalid.example/\">"}'
[[ $("$control" status) == unavailable ]]
MOCK_STATUS='<img src="https://invalid.example/">'
[[ $("$control" status) == unavailable ]]
MOCK_STATE=failed
[[ $("$control" status) == error ]]
"$control" start
[[ $(cat "$XDG_RUNTIME_DIR/action") == start ]]
"$control" stop
[[ $(cat "$XDG_RUNTIME_DIR/action") == stop ]]
"$control" revoke
[[ $("$control" publication) == published ]]
"$control" hide
[[ $("$control" publication) == hidden ]]
"$control" publish
[[ $("$control" publication) == published ]]
MOCK_STATUS='{"version":1,"type":"clipboard_status","enabled":true}'
[[ $("$control" clipboard-status) == clipboard-on ]]
MOCK_STATUS='{"version":1,"type":"clipboard_status","enabled":false}'
[[ $("$control" clipboard-status) == clipboard-off ]]
"$control" clipboard-enable
"$control" clipboard-disable
if "$control" 'start;echo injected'; then exit 1; fi
printf 'PASS fixed actions, service/link statuses and markup-shaped output rejected\n'
