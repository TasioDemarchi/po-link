# H1 · T1 — Inventario y salida virtual

Fecha: 2026-12-19. Base Git: `edce110aade5c2bd731f2c561939f024f7bb7aaf` (árbol limpio al inicio).

## Entorno nativo Linux

| Componente | Versión o identificación |
|---|---|
| Sistema | Omarchy 4.6.1 (Arch), Wayland |
| Kernel | 7.3.6-17-omarchy, x86_64 |
| GPU | AMD Radeon Krackan2, PCI 1002:1902, rev c7 |
| Driver activo | amdgpu (kernel indicado) |
| Mesa | 1:26.3.1-3 |
| Hyprland | 0.57.2, paquete 0.57.2-12.1, commit `11cbc6c577b84ffb1edf4df3fc5b6128c3ae6947` |
| Aquamarine | 0.16.0 |
| Rust / Cargo | 1.100.1 / 1.100.1 |
| Panel físico | eDP-1, 2880×1800, 60.001 Hz, escala 2, posición 0×0, backend DRM |

Inventario obtenido con `cat /etc/os-release`, `uname -srmo`, `pacman -Q hyprland mesa linux-omarchy`, `lspci -nnk -s c4:00.0`, `hyprctl version`, `hyprctl monitors all`, `rustc --version` y `cargo --version`. Windows queda pendiente para las tareas que requieren ambos equipos.

## Prueba reproducible

Desde la sesión Hyprland nativa, con tapa abierta y panel físico activo, sin otros monitores ni pruebas concurrentes, ejecutar desde el repositorio:

```bash
bash -n scripts/h1-t1-monitor.sh
bash scripts/h1-t1-monitor.sh
```

Requiere `hyprctl`, `jq`, `systemd-run`, `systemctl` y las utilidades estándar de Bash disponibles en Omarchy. El script limita la prueba al panel `eDP-1`, registra su modo y los workspaces ocupados, arma un temporizador temporal del usuario a 30 segundos y crea exclusivamente `PO-LINK-T1`. El mismo temporizador realiza la eliminación y la limpieza del registro de workspaces. La prueba exige que el panel siga activo durante cada etapa.

Comandos de IPC empleados (los ejecuta el script con la instancia explícita):

```bash
hyprctl output create headless PO-LINK-T1
hyprctl -j monitors all
hyprctl eval 'hl.monitor({ output = "PO-LINK-T1", mode = "1920x1080@60", position = "auto", scale = 1 })'
hyprctl eval 'hl.monitor({ output = "PO-LINK-T1", mode = "3440x1440@60", position = "auto", scale = 1 })'
hyprctl eval 'hl.monitor({ output = "PO-LINK-T1", mode = "1080x1920@60", position = "auto", scale = 1 })'
hyprctl output remove PO-LINK-T1
hyprctl -j monitors all
```

Referencia de API para esta rama: [hyprctl 0.57](https://wiki.hypr.land/0.57.0/configuring/core/advanced-configuration/using-hyprctl/) y [modos de monitor 0.57](https://wiki.hypr.land/0.57.0/configuring/core/monitors/modes/).

## Evidencia de la sesión real

| Operación | Salida virtual consultada | Estado panel físico |
|---|---|---|
| Inicial | Ausente | Activo, modo original |
| Crear headless | 1920×1080 a 60 Hz, escala 2 | Activo, modo original |
| Ajustar escala y modo | 1920×1080 a 60 Hz, escala 1 | Activo, modo original |
| Ultrawide | 3440×1440 a 60 Hz, escala 1 | Activo, modo original |
| Vertical | 1080×1920 a 60 Hz, escala 1 | Activo, modo original |
| Eliminación por temporizador | Ausente | Activo, modo original |

Las tres resoluciones pertenecieron a la misma salida `PO-LINK-T1` (ID 1, backend headless, posición 1440×0). `hyprctl -j monitors all` confirmó las dimensiones y frecuencia. Los workspaces ocupados 1, 2 y 3 conservaron su monitor `eDP-1` y una ventana cada uno. Workspace físico activo 2. `hyprctl configerrors` devolvió vacío.

Omarchy asignó el workspace 21 a la salida y registró su identidad en `~/.local/state/omarchy/monitors/workspaces`, incluso después de eliminarla. El registro original se restauró eliminando solo la entrada de prueba, comprobando previamente que el contenido resultante tenía el mismo SHA-256 original. `hyprctl reload config-only` recargó las reglas en memoria y se verificó nuevamente el panel. Los hashes de `monitors.lua`, `hyprland.lua`, `workspaces`, `workspaces-merged` y `scaling` coincidieron con los iniciales. La prueba se ajustó para incorporar esta limpieza y verificar el hash.

La segunda ejecución, con la limpieza integrada al temporizador, repitió los tres modos y finalizó con código 0 (`T1 probe passed.`). La comprobación posterior de los cinco hashes volvió a coincidir con el inventario inicial. También pasaron `bash -n scripts/h1-t1-monitor.sh` y `git diff --check`.

## Recuperación local

- El panel físico nunca se deshabilita durante T1. La salida virtual se retira automáticamente al cabo de 30 s, incluso si el proceso principal termina. La limpieza verifica que `eDP-1` siga activo antes de eliminarla.
- Si hace falta recuperar desde una terminal local o TTY (`Ctrl+Alt+F3`, iniciar sesión con el mismo usuario), consultar `hyprctl instances` y seleccionar la instancia gráfica original. Usar el identificador exacto, evitando afectar otra sesión.

```bash
export HYPRLAND_INSTANCE_SIGNATURE='<firma de la instancia original>'
export XDG_RUNTIME_DIR="/run/user/$(id -u)"
hyprctl -i "$HYPRLAND_INSTANCE_SIGNATURE" monitors all
```

Si el panel no está activo, solicitar primero su modo original mediante `hyprctl -i "$HYPRLAND_INSTANCE_SIGNATURE" eval 'hl.monitor({ output = "eDP-1", mode = "2880x1800@60", position = "0x0", scale = 2 })'` y verificar `monitors all` antes de quitar la salida virtual. Si estaba apagado por DPMS, comprobar que la pantalla física se haya encendido antes de continuar. Si el panel está activo y la salida de prueba existe, ejecutar `bash scripts/h1-t1-monitor.sh cleanup <hash-original-mostrado-por-la-prueba>` y comprobar nuevamente monitores y hash. Si el contenido del estado cambió por otros motivos, la limpieza debe abortar para preservar esos cambios. El procedimiento depende de que Hyprland y el sistema operativo sigan operativos.

Consultar el resultado del mecanismo independiente con `journalctl --user -u po-link-h1-t1-cleanup.service --no-pager`.

## Alcance de la evidencia

Viabilidad local demostrada de crear, cambiar las dimensiones y retirar un monitor virtual dentro de la sesión existente. El cambio se verificó con el estado del compositor. Quedan por validar la captura real, encoder, entradas, rendimiento, traslado/restauración de sesiones, tapa y recuperación ante pérdida de enlace en las tareas posteriores.
