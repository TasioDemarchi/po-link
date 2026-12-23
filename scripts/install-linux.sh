#!/usr/bin/env bash
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
app="$HOME/.local/lib/po-link"
unit="$HOME/.config/systemd/user/po-link-host.service"
launcher="$HOME/.local/share/applications/po-link.desktop"
state="${XDG_STATE_HOME:-$HOME/.local/state}"

if [[ ${1:-} == uninstall && $# == 1 ]]; then
    [[ -f "$app/installed-by-po-link" && -f "$unit" ]] || { echo 'No managed installation found' >&2; exit 1; }
    systemctl --user disable --now po-link-host.service
    # Do not remove the recovery code until its independent watchdog has finished.
    for ((attempt=0; attempt<60; attempt++)); do
        systemctl --user is-active --quiet po-link-recovery.service || break
        sleep 1
    done
    if systemctl --user is-active --quiet po-link-recovery.service ||
        find "$state/po-link-workspaces" -type f -name '*.json' -print -quit 2>/dev/null | grep -q .; then
        echo 'Recovery pending; retain installation and follow H4 recovery instructions.' >&2
        exit 1
    fi
    if [[ -f "${XDG_CONFIG_HOME:-$HOME/.config}/omarchy/plugins/po-link.host/.installed-by-po-link" ]]; then
        "$repo/scripts/install-omarchy-plugin.sh" uninstall
    fi
    rm -- "$unit"
    rm -f -- "$launcher"
    systemctl --user daemon-reload
    rm -r -- "$app"
    echo "Removed user service and binaries. Identity retained in $state/po-link."
    exit
fi

if [[ ${1:-} != install || $# != 4 ]]; then
    echo "Usage: $0 install IPv4/prefix[,IPv4/prefix] /path/to/gliff-server /path/to/gliff-source | uninstall" >&2
    exit 2
fi
lan=$2
renderer=$(realpath -- "$3")
source=$(realpath -- "$4")
[[ $lan =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+/[0-9]+(,[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+/[0-9]+)*$ && -x "$renderer" && -f "$source/LICENSE" && -f "$source/NOTICE" ]]
[[ ! -e "$app" && ! -L "$app" && ! -e "$unit" && ! -L "$unit" && ! -e "$launcher" && ! -L "$launcher" ]] || { echo 'Installation exists; uninstall first.' >&2; exit 1; }
[[ $(rustc --version) == 'rustc 1.100.1 '* ]]
command -v wl-copy wl-paste >/dev/null
systemctl --user is-active --quiet graphical-session.target
(cd "$repo/apps/linux-host" && cargo build --offline --locked)
install -d -m 755 "$(dirname "$app")" "$(dirname "$unit")" "$(dirname "$launcher")"
umask 077
stage=$(mktemp -d "$(dirname "$app")/.po-link-install.XXXXXX")
installed=false
unit_created=false
launcher_created=false
cleanup() {
    local result=$?
    if ((result != 0)); then
        if $unit_created; then
            systemctl --user disable --now po-link-host.service || true
            rm -f -- "$unit"
            systemctl --user daemon-reload || true
        fi
        if $launcher_created; then rm -f -- "$launcher"; fi
        if $installed; then rm -r -- "$app"; fi
    fi
    if [[ -d "$stage" ]]; then rm -r -- "$stage"; fi
}
trap cleanup EXIT
install -m 755 "$repo/apps/linux-host/target/debug/po-link-host" "$stage/po-link-host"
install -m 755 "$renderer" "$stage/gliff-server"
install -m 755 "$repo/scripts/po-link-host-menu.sh" "$stage/host-menu"
install -m 644 "$source/LICENSE" "$stage/GLIFF-LICENSE"
install -m 644 "$source/NOTICE" "$stage/GLIFF-NOTICE"
(cd "$source" && cargo tree --offline --locked -p gliff-server -e normal,build --prefix none --format '{p} | {l}') > "$stage/gliff-dependencies.txt"
(cd "$repo/apps/linux-host" && cargo tree --offline --locked -e normal,build --prefix none --format '{p} | {l}') > "$stage/host-dependencies.txt"
# Archive available registry notice files for the exact local dependency trees.
mkdir "$stage/notices"
while read -r name version _; do
    [[ $version == v* ]] || continue
    package="$name-${version#v}"
    for crate in "${CARGO_HOME:-$HOME/.cargo}"/registry/src/*/"$package"; do
        [[ -d "$crate" ]] || continue
        while IFS= read -r -d '' notice; do
            relative=${notice#"$crate/"}
            install -D -m 644 "$notice" "$stage/notices/$package/$relative"
        done < <(find "$crate" -maxdepth 2 -type f \( -iname 'license*' -o -iname 'notice*' -o -iname 'copying*' -o -iname 'copyright*' \) -print0)
    done
done < <(cat "$stage/gliff-dependencies.txt" "$stage/host-dependencies.txt" | sort -u)
printf 'PO_LINK_LAN=%s\n' "$lan" > "$stage/host.env"
git -C "$repo" rev-parse HEAD > "$stage/installed-by-po-link"
(cd "$stage" && sha256sum po-link-host gliff-server > SHA256SUMS)
mv -- "$stage" "$app"
installed=true
install -m 644 "$repo/apps/linux-host/systemd/po-link-host.service" "$unit"
unit_created=true
cat > "$launcher" <<DESKTOP
[Desktop Entry]
Name=po-link
Comment=Administrar servicio y vinculación de Windows
Type=Application
Exec=omarchy-launch-tui --title=po-link "$app/host-menu"
Icon=network-workgroup
Terminal=false
Categories=Network;RemoteAccess;
StartupNotify=false
DESKTOP
launcher_created=true
systemctl --user daemon-reload
systemctl --user enable --now po-link-host.service
for ((attempt=0; attempt<20; attempt++)); do
    if [[ -S "$XDG_RUNTIME_DIR/po-link/control.sock" ]]; then
        "$app/po-link-host" --socket "$XDG_RUNTIME_DIR/po-link/control.sock" --local pair_status
        "$repo/scripts/install-omarchy-plugin.sh" install
        echo 'Installed po-link user service.'
        exit 0
    fi
    sleep 0.25
done
echo 'Host did not become ready' >&2
exit 1
