# H4 · T14 — Energía y tapa

Fecha 2026-12-21. Base H4 `29e5fd668a10cba267b505c29073ba3b25f9efbe`, working tree T13 completado conservado. Omarchy 4.6.1, Hyprland 0.57.2, kernel 7.3.6-17-omarchy, Rust/Cargo 1.100.1, systemd 262.2-1-arch y Radeon 840M. Entorno Linux nativo; la implementación permanece en el clon Omarchy. Windows conserva H3 y su inventario T13.

## Política acordada

El usuario eligió permitir el cierre de tapa sin bloquear Omarchy solamente durante una sesión po-link interactiva autenticada y ya activa, preservando los demás mecanismos de bloqueo. Logind conserva la política de suspensión original cuando se detiene el host. El inhibidor cubre exclusivamente el manejo de tapa; las acciones manuales de suspensión y las políticas de idle siguen vigentes. Si el servicio se detiene con tapa cerrada, logind puede aplicar inmediatamente su política original; abrir la tapa para la recuperación local. No se habilita acceso remoto a una sesión que ya esté bloqueada.

## Implementación

- `power.rs` pide a logind un inhibidor de bajo nivel mediante `libsystemd` (D-Bus `Inhibit`, `handle-lid-switch`, `block`). Duplica el descriptor con `CLOEXEC`; se adquiere al iniciar el host con `--inhibit-lid` y se libera tras detener las sesiones y restaurar workspaces. Error explícito de inicio si el inhibidor solicitado falla. La unidad prevista incluye el argumento, sin instalarla permanentemente. Se conserva `KillMode=mixed` y el límite de parada de T13.
- El host valida que Omarchy informe estado desbloqueado antes de conceder una apertura de video autenticada. Una respuesta ambigua o fallida rechaza la apertura. Para la sesión interactiva con inhibidor se crea un directorio privado y una concesión de transporte mediante un archivo bloqueado por el host, liberado al terminar el relay, revocar, o morir el proceso. El motor recibe el helper de tapa incorporado y `--lid-continuity`.
- El parche Gliff T14 inicia el guard solamente después de capturar e iniciar el envío de video. El guard verifica el monitor virtual como única salida activa, la sesión Omarchy desbloqueada y la tapa abierta al armarse. Reemplaza temporalmente el binding de cierre del interruptor físico conocido, con una descripción verificable; la notebook usa `switch:on:Lid Switch` y el binding Omarchy de tipo `exec_cmd` sin descripción. El helper que se ejecuta en el evento requiere ambos bloqueos exclusivos (transporte y guard), estado desbloqueado y salida virtual activa; si falla cualquiera de estos requisitos, el comando cae al handler Omarchy original. La apertura de tapa conserva el binding original.
- El guard consulta el estado del bloqueo Omarchy fuera del hilo de captura. Si se bloquea la sesión, termina el acceso interactivo y Gliff libera entradas/captura y restaura T13. Al cerrar el canal el guard libera su concesión, revierte el binding y solicita bloqueo local si la tapa sigue cerrada. El motor dispone de recuperación de la política ante terminación inesperada del helper. La verificación física usa ACPI cuando existe (igual que Omarchy), y logind como alternativa. El binding se reemplaza solamente en memoria y T13 recarga la configuración original al restaurar. Una recarga de configuración durante la sesión puede restablecer el comportamiento Omarchy y provocar que el cierre bloquee el escritorio; se prioriza preservar el bloqueo.

La topología validada es la notebook Omarchy con su panel interno y binding de tapa predeterminado. No se adoptó una política general de desbloqueo remoto; el usuario sigue autenticándose en Omarchy localmente. La detección de pérdidas de enlace silenciosas y el watchdog de caídas y reinicios corresponden a T16. No se hicieron cambios permanentes en configuración de energía, Hyprland ni firewall.

## Validación reproducible

Construir el host desde `apps/linux-host` y Gliff Linux en el árbol upstream `fc8cb3bf7e940ac8820ca16efb3735c150283061` con los parches T9, T10, T11, T13 y T14 en orden. Iniciar una instancia aislada, reemplazando las rutas y la IP por las del entorno actual:

```bash
folder=$(mktemp -d /tmp/po-link-t14-XXXXXX)
mkdir -m 700 "$folder/state"
cp apps/linux-host/src/workspaces.py "$folder/recover.py"
systemd-run --user --unit=po-link-t14-test --collect \
  --property=KillMode=mixed --property=TimeoutStopSec=60s \
  --property=RuntimeMaxSec=100s --setenv=PO_LINK_VIDEO_ENGINE=/ruta/gliff-server \
  --setenv=HYPRLAND_INSTANCE_SIGNATURE="$HYPRLAND_INSTANCE_SIGNATURE" \
  --setenv=XDG_RUNTIME_DIR="$XDG_RUNTIME_DIR" \
  "$PWD/apps/linux-host/target/debug/po-link-host" --inhibit-lid \
  --socket "$folder/control.sock" --lan 192.168.68.58/22 --state-dir "$folder/state"
systemd-inhibit --list --no-pager
systemd-run --user --unit=po-link-t14-test-recovery --on-active=75s \
  --timer-property=AccuracySec=1s --setenv=XDG_RUNTIME_DIR="$XDG_RUNTIME_DIR" \
  --collect /usr/bin/bash -c 'systemctl --user stop po-link-t14-test; /usr/bin/python3 "$1" recover "$2" gliff-1' \
  recovery "$folder/recover.py" "$HYPRLAND_INSTANCE_SIGNATURE"
systemctl --user is-active po-link-t14-test-recovery.timer
```

Para la prueba física, acordar con el usuario el cierre y apertura de tapa; iniciar con tapa abierta y esperar a que el guard esté activo. Ejecutar `PYTHONDONTWRITEBYTECODE=1 python tests/integration/t14-lid.py 192.168.68.58 "$folder/control.sock" "$folder/frames.csv"`. La prueba de bloqueo manual `tests/integration/t14-lock.py` recibe IP y socket, requiere usuario disponible para desbloquear localmente y debe comenzar con el host aislado limpio y el temporizador activo. Ambas reutilizan el probe nativo Gliff y TLS de T13. Al finalizar satisfactorio, detener unidad del host y temporizador, verificar panel, `omarchy-shell lock status`, `systemd-inhibit --list` y ausencia de snapshot pendiente. Si hay un fallo, dejar actuar el temporizador (detiene primero el host y después ejecuta la recuperación de T13); ver [recuperación local T13](h4-t13-workspaces.md).

## Evidencia real

| Prueba | Resultado |
|---|---|
| Inhibidor en ejecución directa y unidad transitoria nativa | `systemd-inhibit --list` confirmó `who=po-link`, PID del host, `what=handle-lid-switch`, `mode=block`. Tras SIGTERM y `systemctl --user stop`, desapareció el inhibidor y se retiró el socket. Cinco inhibidores originales permanecieron. |
| T13 con T14 activo y tapa abierta | Dos ventanas originales, ida y vuelta, 1440×900 Dual420 cap 30 (30,0 FPS), 900×1200 Dual420 cap 60 (57,5 FPS), sin gaps >100 ms. Binding de tapa activado y liberado en cada sesión. |
| Primera prueba física, logind | Usuario confirmó cierre y reapertura, monitor virtual y aplicaciones conservados, pero logind no reportó transición al comprobador. Ensayo sin acreditación de cierre por sensor; corregido para leer ACPI directamente. |
| Segunda prueba física, ACPI | Sensor registró cierre y reapertura, 12,20 s observados, dos identidades originales en el monitor virtual activo y Omarchy desbloqueado. Probe GPU por TLS decodificó 366 cuadros en el intervalo observado. En la muestra total de 38,6 s se observaron 1013 cuadros, 26,2 FPS, 55 gaps >100 ms, con intervalos de 10–14 FPS durante parte de la muestra. Continuidad confirmada; queda pendiente medir rendimiento sostenido bajo tapa/carga en la validación integral. |
| Bloqueo manual durante sesión activa | Usuario autorizó la prueba. `omarchy-system-lock` produjo bloqueo, el guard terminó el canal, host rechazó `interactive_open` y `video_open` mientras persistió el bloqueo y mantuvo autenticación de control válida. Panel y workspaces originales restaurados. Usuario desbloqueó físicamente; estado unlocked confirmado. |
| Permisos de excepción | Callback `on-close` invocado sin concesiones activas falló explícitamente; el binding dinámico incluye el handler Omarchy de reserva. |
| Regresiones Linux/TLS | Host build/fmt/Clippy/test (6), Gliff servidor/captura/input 49+23+22, T7/T9/T10 41 comprobaciones TLS exitosas. |

Evidencia privada: `/tmp/po-link-t14-physical-acpi-2DOSj6/probe.log`, `frames.csv` y `/tmp/po-link-t14-lock-x1pkuX/probe.log`; journal de usuario `po-link-t14-acpi.service`, `po-link-t14-lock.service` y `po-link-t14-open.service`. SHA-256 del host final `f054ea838e818fef1772889b72cd191328554cf2b668a1fff496aedc6d6cf730`, Gliff Linux `78b17ec10a3daf21b20de8911229041c102077fe8aa02db3053e2e7f95bc85ec`.

Estado al cierre: tapa abierta, sesión desbloqueada, eDP-1 único activo a 2880×1800@60.001, escala 2, DPMS activo, workspace 2, dos ventanas en sus workspaces 1 y 2. Cinco archivos de configuración/estado iguales al snapshot original de T13; binding de tapa original, ningún inhibidor de po-link, snapshot ni concesión de tapa pendiente; unidades/temporizadores de prueba retirados y puertos 48126/48127 libres. Sin instalación persistente, sin modificaciones Windows ni firewall. T14 completada; T15 y T16 pendientes.
