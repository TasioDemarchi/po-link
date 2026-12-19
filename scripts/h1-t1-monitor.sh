#!/usr/bin/env bash
# Native Hyprland T1 probe. Keep the physical panel enabled throughout.
set -euo pipefail

instance=${HYPRLAND_INSTANCE_SIGNATURE:?Run inside the Hyprland session}
panel=eDP-1
virtual=PO-LINK-T1
unit=po-link-h1-t1-cleanup
workspace_state=${XDG_STATE_HOME:-$HOME/.local/state}/omarchy/monitors/workspaces

state_hash() { sha256sum "$workspace_state" | cut -d ' ' -f 1; }

hypr() { timeout 5s hyprctl --instance "$instance" "$@"; }
monitors() { hypr -j monitors all; }
panel_active() {
    jq -e --arg panel "$panel" 'any(.[]; .name == $panel and .disabled == false and .dpmsStatus == true)' >/dev/null
}
virtual_absent() {
    jq -e --arg virtual "$virtual" 'all(.[]; .name != $virtual)' >/dev/null
}
cleanup() {
    local original_hash=$1 state candidate candidate_hash
    state=$(monitors) || return 1
    panel_active <<< "$state" || return 1
    if ! virtual_absent <<< "$state"; then
        hypr output remove "$virtual" || return 1
    fi
    state=$(monitors) || return 1
    virtual_absent <<< "$state" && panel_active <<< "$state" || return 1

    # Omarchy remembers the new monitor's workspace block on disk. Remove
    # only the test identity and only if that restores the original bytes.
    if [[ $(state_hash) != "$original_hash" ]]; then
        candidate=$(sed '/^[0-9][0-9]*\t\tPO-LINK-T1$/d' "$workspace_state") || return 1
        candidate_hash=$(printf '%s\n' "$candidate" | sha256sum | cut -d ' ' -f 1)
        [[ $candidate_hash == "$original_hash" ]] || return 1
        printf '%s\n' "$candidate" > "$workspace_state" || return 1
        hypr reload config-only || return 1
        [[ $(state_hash) == "$original_hash" ]] || return 1
    fi
}
if [[ ${1:-} == cleanup ]]; then
    cleanup "${2:?Original workspace state SHA-256 required}"
    exit
fi

summary() {
    jq '[.[] | {name, id, width, height, refreshRate, x, y, scale, transform, disabled, dpmsStatus, backend: .hardwareDetails.backend, workspace: .activeWorkspace.id}]'
}
workspaces() {
    hypr -j workspaces | jq -Sc '[.[] | select(.windows > 0) | {id, monitor, windows}] | sort_by(.id)'
}
check_panel() {
    jq -e --arg panel "$panel" --argjson baseline "$baseline" 'any(.[]; .name == $panel and (. | {width,height,refreshRate,x,y,scale,transform,disabled,dpmsStatus}) == $baseline)' >/dev/null
}

before=$(monitors)
panel_active <<< "$before"
virtual_absent <<< "$before"
# This case is intentionally limited to the notebook's single active output.
jq -e --arg panel "$panel" 'length == 1 and .[0].name == $panel' <<< "$before" >/dev/null
baseline=$(jq -c --arg panel "$panel" '.[] | select(.name == $panel) | {width,height,refreshRate,x,y,scale,transform,disabled,dpmsStatus}' <<< "$before")
workspace_before=$(workspaces)
original_hash=$(state_hash)
printf 'Workspace state SHA-256: %s\n' "$original_hash"
printf 'Baseline monitors:\n'
summary <<< "$before"
printf 'Occupied workspaces: %s\n' "$workspace_before"

# Independent user timer remains armed if the test process is interrupted.
# The cleanup itself refuses to remove the virtual output if the panel is unavailable.
script=$(realpath "$0")
systemd-run --user --unit="$unit" --on-active=30s --timer-property=AccuracySec=1s \
    --setenv="HYPRLAND_INSTANCE_SIGNATURE=$instance" --setenv="XDG_STATE_HOME=${XDG_STATE_HOME:-$HOME/.local/state}" \
    --collect /usr/bin/bash "$script" cleanup "$original_hash"
systemctl --user is-active "$unit.timer"
trap 'cleanup "$original_hash" || printf "Cleanup failed; use the local recovery procedure.\n" >&2' EXIT
trap 'exit 130' INT TERM

hypr output create headless "$virtual"
state=$(monitors)
summary <<< "$state"
check_panel <<< "$state"
jq -e --arg virtual "$virtual" 'any(.[]; .name == $virtual and .disabled == false and .hardwareDetails.backend == "headless")' <<< "$state" >/dev/null

for mode in 1920x1080 3440x1440 1080x1920; do
    hypr eval "hl.monitor({ output = \"$virtual\", mode = \"$mode@60\", position = \"auto\", scale = 1 })"
    state=$(monitors)
    summary <<< "$state"
    check_panel <<< "$state"
    jq -e --arg virtual "$virtual" --arg mode "$mode" 'any(.[]; .name == $virtual and .disabled == false and .scale == 1 and .refreshRate == 60 and ("\(.width)x\(.height)" == $mode))' <<< "$state" >/dev/null
done

# Let the independent timer perform removal, proving this recovery path.
for ((attempt=0; attempt<40; attempt++)); do
    state=$(monitors)
    check_panel <<< "$state"
    if virtual_absent <<< "$state" && ! systemctl --user is-active --quiet "$unit.timer" "$unit.service"; then break; fi
    sleep 1
done
virtual_absent <<< "$state"
[[ $(state_hash) == "$original_hash" ]]
printf 'Final monitors:\n'
summary <<< "$state"
workspace_after=$(workspaces)
printf 'Occupied workspaces: %s\n' "$workspace_after"
[[ "$workspace_after" == "$workspace_before" ]]
[[ $(hypr configerrors) == '' ]]
printf 'T1 probe passed.\n'
trap - EXIT
