#!/usr/bin/env bash
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
id=po-link.host
source="$repo/apps/linux-host/omarchy-plugin"
plugin="${XDG_CONFIG_HOME:-$HOME/.config}/omarchy/plugins/$id"
launcher="$HOME/.local/share/applications/po-link.desktop"
marker="$plugin/.installed-by-po-link"

remove_plugin_files() {
    # Retain any user-added files. Never remove other plugin directories.
    for file in manifest.json HostWidget.qml host-control.sh icon.png i18n/en.json i18n/es.json .installed-by-po-link; do
        if [[ -f "$plugin/$file" ]]; then unlink "$plugin/$file"; fi
    done
    rmdir "$plugin/i18n" "$plugin" 2>/dev/null || true
}

if [[ ${1:-} == uninstall && $# == 1 ]]; then
    [[ -f "$marker" && ! -L "$plugin" ]] || { echo 'No managed po-link plugin found' >&2; exit 1; }
    omarchy plugin disable "$id"
    if [[ -f "$launcher" ]] && grep -Fxq "Exec=omarchy-shell shell summon $id {}" "$launcher"; then
        unlink "$launcher"
    fi
    remove_plugin_files
    omarchy-shell shell reloadPlugins
    exit 0
fi

if [[ ${1:-} != install || $# != 1 ]]; then
    echo "Usage: $0 install | uninstall" >&2; exit 2
fi
[[ -f "$HOME/.local/lib/po-link/installed-by-po-link" ]] || { echo 'Install po-link host first' >&2; exit 1; }
[[ ! -e "$plugin" && ! -L "$plugin" ]] || { echo 'Plugin already exists; uninstall first.' >&2; exit 1; }
if [[ -e "$launcher" ]]; then
    [[ ! -L "$launcher" ]] && grep -Fxq 'Name=po-link' "$launcher" &&
        grep -Fxq "Exec=omarchy-launch-tui --title=po-link \"$HOME/.local/lib/po-link/host-menu\"" "$launcher" ||
        { echo 'Existing launcher is not managed by po-link' >&2; exit 1; }
fi
omarchy plugin validate "$source"
install -d -m 755 "$plugin/i18n" "$(dirname "$launcher")"
launcher_stage=$(mktemp --suffix=.desktop "$(dirname "$launcher")/.po-link-XXXXXX")
cleanup() {
    local result=$?
    if ((result != 0)); then
        omarchy plugin disable "$id" >/dev/null 2>&1 || true
        remove_plugin_files
        omarchy-shell shell reloadPlugins >/dev/null 2>&1 || true
    fi
    if [[ -f "$launcher_stage" ]]; then unlink "$launcher_stage"; fi
}
trap cleanup EXIT
for file in manifest.json HostWidget.qml icon.png i18n/en.json i18n/es.json; do
    install -m 644 "$source/$file" "$plugin/$file"
done
install -m 755 "$source/host-control.sh" "$plugin/host-control.sh"
git -C "$repo" rev-parse HEAD > "$marker"
# Reload and register the new icon through Omarchy's native configuration tools.
omarchy-shell shell reloadPlugins
omarchy bar put "$id" --section right
wait_for_widget() {
    for ((attempt=0; attempt<25; attempt++)); do
        if omarchy-shell shell debugBarGeometry 2>/dev/null | jq -e --arg id "$id" 'any(.[]; .id == $id and .itemWidth > 0 and .itemHeight > 0)' >/dev/null 2>&1; then
            return 0
        fi
        sleep 0.2
    done
    return 1
}
# A previously loaded QML component can survive a registry refresh on some
# Omarchy builds. Restart the shell only if the widget did not instantiate.
if ! wait_for_widget; then
    omarchy restart shell
    wait_for_widget
fi
# The application launcher opens the same graphical bar panel.
cat > "$launcher_stage" <<DESKTOP
[Desktop Entry]
Name=po-link
Comment=Administrar servicio y vinculación de Windows
Type=Application
Exec=omarchy-shell shell summon $id {}
Icon=$plugin/icon.png
Terminal=false
Categories=Network;RemoteAccess;
StartupNotify=false
DESKTOP
desktop-file-validate "$launcher_stage"
chmod 644 "$launcher_stage"
mv -f -- "$launcher_stage" "$launcher"
echo 'Installed po-link Omarchy bar plugin.'
