# H1 · T2 — Traslado y restauración de workspaces

Fecha: 2026-12-19. Omarchy 4.6.1, Hyprland 0.57.2 y GPU AMD Krackan2 (amdgpu), mismo equipo que [T1](h1-t1-monitor-virtual.md). Base H1 `edce110aade5c2bd731f2c561939f024f7bb7aaf`.

## Prueba nativa de continuidad

La prueba parte de un único panel activo `eDP-1` (2880×1800, 60.001 Hz, escala 2, posición 0×0) y tres workspaces ocupados (1, 2, 3). Había una ventana real abierta en cada uno; se verificaron las identidades y PIDs de las tres ventanas, sin guardar títulos ni contenido de aplicaciones en Git.

Ejecutar desde la notebook, con la tapa abierta y sin interactuar durante la prueba:

```bash
python3 scripts/h1-t2-restore.py
```

El script guarda un snapshot local y privado en `/tmp`, arma un temporizador transitorio del gestor systemd de usuario a 25 s y verifica que se encuentre activo antes de cambiar la sesión. Crea `PO-LINK-T2` a 3440×1440@60, escala 1, y valida el backend headless. Mueve los workspaces completos y verifica las ventanas antes de deshabilitar `eDP-1`. La recuperación independiente vuelve a habilitar el panel, comprueba el modo y DPMS, restaura los workspaces (siguiendo las identidades de las ventanas aunque Omarchy cambie los IDs) y, solo entonces, elimina la salida virtual. En caso de conflicto inesperado, conserva la salida virtual después de recuperar el panel físico y reporta el fallo.

Comandos IPC principales (ejecutados por el script con la instancia concreta):

```bash
hyprctl output create headless PO-LINK-T2
hyprctl eval 'hl.monitor({ output = "PO-LINK-T2", mode = "3440x1440@60", position = "auto", scale = 1 })'
hyprctl dispatch 'hl.dsp.workspace.move({ workspace = "1", monitor = "PO-LINK-T2" })'
hyprctl eval 'hl.monitor({ output = "eDP-1", disabled = true })'
hyprctl eval 'hl.monitor({ output = "eDP-1", disabled = false, mode = "2880x1800@60.001", position = "0x0", scale = 2, transform = 0 })'
hyprctl dispatch 'hl.dsp.dpms({ action = "enable", monitor = "eDP-1" })'
hyprctl output remove PO-LINK-T2
```

Los comandos aislados anteriores son evidencia de IPC, deben ejecutarse únicamente dentro de la prueba protegida. Referencia [dispatchers de Hyprland 0.57](https://wiki.hypr.land/0.57.0/configuring/core/dispatchers/).

## Resultados de traslado y recuperación

| Estado | Observación |
|---|---|
| Inicio | Tres ventanas reales en workspaces 1–3 de eDP-1, workspace activo 2 |
| Virtual creado | 3440×1440 a 60 Hz, backend headless, verificado antes de intervenir el panel |
| Traslado | Tres identidades de ventana y PIDs originales en el virtual |
| Panel deshabilitado | eDP-1 inactivo y virtual activo; las tres ventanas originales siguen en la salida virtual |
| Recuperación | eDP-1 reactivado y modo original verificado antes de eliminar el virtual |
| Estado final | Las tres ventanas regresaron al panel, mismas identidades y PIDs, IDs originales 1–3, workspace activo 2; el virtual ya no existe |

En la primera ejecución el temporizador reactivó el panel y devolvió las aplicaciones, pero Omarchy renumeró workspaces e impidió una restauración de ID inmediata por colisión. El mecanismo dejó la salida virtual disponible por seguridad. Se corrigió la restauración para procesar primero destinos libres y resolver ciclos con un ID temporal, sin fusionar workspaces. Se completó la recuperación manual con el snapshot original y después se repitió la prueba completa. La segunda ejecución terminó con código 0: `T2 workspace and panel probe passed`. El journal de `po-link-h1-t2-recovery.service` confirmó `Recovery completed`.

Tras ambas recuperaciones se comprobaron los hashes de `~/.config/hypr/monitors.lua`, `hyprland.lua` y los archivos de estado `workspaces`, `workspaces-merged` y `scaling`: todos coinciden con la línea base. La puesta a punto de Omarchy introduce una asignación persistente del bloque de workspaces a la salida creada; el script elimina exclusivamente esa asignación si reproduce los bytes originales y recarga `config-only`. No se modifica la política persistente de monitores ni energía.

## Tapa y energía

Omarchy detecta clamshell por conectores DRM físicos. Una salida headless por sí sola no satisface ese criterio. El cierre puede bloquear la sesión y logind puede suspender el equipo. Se verificó que `systemd-inhibit --what=handle-lid-switch --mode=block` se adquiere en el usuario de la sesión y desaparece cuando termina el comando.

```bash
systemd-inhibit --no-ask-password --what=handle-lid-switch --mode=block \
  --who=po-link-T2 --why='Prueba temporal de tapa' \
  python3 scripts/h1-t2-restore.py --lid
```

El modo de tapa arma la recuperación a 55 s. Cerrar la tapa al apagarse el panel, mantenerla cerrada unos segundos y abrirla. El script consulta `LidClosed` de logind, verifica que la salida virtual siga presente y que los workspaces conserven las ventanas durante el cierre y la reapertura. La política de bloqueo de Omarchy queda activa; si se bloquea la sesión, desbloquearla localmente una vez restaurado el panel. No dejar la notebook cerrada al salir del inhibidor. Referencia [systemd-inhibit](https://www.freedesktop.org/software/systemd/man/latest/systemd-inhibit.html).

Prueba física realizada el 2026-12-19 con colaboración del usuario. El panel estaba deshabilitado y los workspaces en el virtual antes del cierre. Logind informó tapa cerrada, Hyprland respondió al IPC, el virtual permaneció habilitado con DPMS activo y se verificaron las tres ventanas originales. Se confirmó la reapertura por logind y se verificaron nuevamente las ventanas en el virtual. El temporizador recuperó automáticamente el panel y los workspaces. La prueba terminó con código 0 (`T2 workspace and panel probe passed`). La lista final de inhibidores coincidió con la inicial (seis entradas, ninguna de po-link), tapa abierta, panel a 2880×1800 a 60.001 Hz con DPMS activo, workspace activo 2, workspaces 1–3 con sus aplicaciones originales y salida virtual ausente. `hyprctl configerrors` vacío. Los cinco hashes de configuración/estado de monitores se verificaron iguales a los originales. La prueba confirma continuidad durante el cierre y recuperación con el inhibidor, dejando la validación de acceso remoto y tratamiento de sesión bloqueada para sus tareas correspondientes.

## Recuperación local

Si la pantalla tarda en volver, abrir la tapa y esperar el temporizador (25 s o 55 s en modo tapa). Si hace falta, usar una TTY (`Ctrl+Alt+F3`) con el mismo usuario, `hyprctl instances` para identificar la sesión y exportar `HYPRLAND_INSTANCE_SIGNATURE` y `XDG_RUNTIME_DIR` según [T1](h1-t1-monitor-virtual.md). Ejecutar desde el repositorio:

```bash
python3 scripts/h1-t2-restore.py recover /tmp/po-link-t2-XXXX/baseline.json
```

La ruta exacta se imprime antes de iniciar cada prueba. Consultar `journalctl --user -u po-link-h1-t2-recovery.service --no-pager` y `hyprctl monitors all` para verificar recuperación y salida física. Si falla el IPC del compositor o el sistema operativo, el temporizador no puede recuperar la sesión por sí solo.
