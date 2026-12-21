# H4 · T13 — Automatización de workspaces

Fecha 2026-12-21. Base Git `29e5fd668a10cba267b505c29073ba3b25f9efbe`. H3 aprobado por [revisión independiente](h3-review-final.md). Omarchy 4.6.1, Hyprland 0.57.2, Rust/Cargo 1.100.1, Radeon 840M. Windows build 26300, SDK .NET 10.0.405 y runtime Windows Desktop 10.0.16 comprobados mediante SSH estricto. Ambos clones limpios en la base antes de implementar; acceso SSH inverso verificado desde Windows (`omarchy-dev`).

## Implementación

El host incorpora `apps/linux-host/src/workspaces.py` y pasa el flag `--continuity` al Gliff Linux parcheado exclusivamente en la sesión interactiva autorizada por TLS. El protocolo, los parches Windows, el control de FPS, los modos de video y el mapeo de entradas de H3 se conservan. La sesión de solo video conserva su salida headless sin trasladar aplicaciones.

1. Antes de solicitar la salida headless, guardar un snapshot privado por instancia del compositor con identidad y modo del panel, workspace activo, IDs de workspaces, identidades de ventanas y PIDs, foco y contenidos de cinco archivos de configuración/estado de Omarchy. Excluir títulos, contenido de ventanas y credenciales. Serializar las operaciones sobre el snapshot con `flock` y rechazar nuevas transacciones mientras exista una recuperación pendiente.
2. Usar el mecanismo de asignación de nombre y creación de Gliff. Confirmar salida headless activa, panel disponible y traslado de las ventanas originales antes de deshabilitar el panel. Verificar nuevamente el estado tras el cambio.
3. En cierre normal o fallo de configuración, liberar captura e input mediante el orden existente de `ServedOutput` y ejecutar recuperación en `SessionOutput::drop`. Recuperar primero el panel y verificar modo/DPMS; trasladar workspaces completos (incluidos los creados durante la sesión), siguiendo los grupos de ventanas supervivientes por dirección/PID. Resolver colisiones de IDs usando un ID libre si es necesario. Restaurar workspace activo, eliminar la salida virtual solo después de confirmar el panel y que el virtual no tenga ventanas, verificar el estado final y eliminar únicamente la fila de asignación temporal si reproduce los bytes originales. Recargar configuración, comprobar los cinco archivos y conservar el snapshot ante cualquier fallo.
4. La recuperación sin snapshot es idempotente. Repetir `enter` durante un traslado ya confirmado verifica el estado sin deshabilitar nuevamente el panel. El cierre del host permite tiempo adicional de gracia para la restauración. La unidad propuesta usa `KillMode=mixed` y 60 s de plazo para la parada del host antes de la terminación forzada del grupo; ninguna unidad persistente fue instalada.

El alcance validado es un panel interno activo con workspaces normales numerados, sin salidas adicionales ni estado de workspaces fusionados previo. Si la topología o el estado original es incompatible, se rechaza la preparación antes de crear el monitor. Una modificación concurrente de configuración o conflicto inesperado de identidad/agrupación se reporta conservando el snapshot y, si aún no se verificó la restauración, la salida virtual. Las aplicaciones que el usuario cerró durante la sesión no se reabren. La recuperación automática ante caída abrupta de procesos, red, reinicio y apagado del sistema, y la gestión de tapa/suspensión corresponden a T14/T16.

## Recuperación local independiente

Antes de la prueba, copiar el helper a un directorio privado e iniciar un temporizador transitorio de usuario que se ejecute independientemente del proceso de prueba. La instancia exacta se obtiene de `$HYPRLAND_INSTANCE_SIGNATURE`. Para una prueba directa con una salida `gliff-1`, preparar el snapshot y verificar que el temporizador esté activo antes de crear la salida. Ejemplo reproducible con tapa abierta, desde Omarchy:

```bash
sig=$HYPRLAND_INSTANCE_SIGNATURE
folder=$(mktemp -d /tmp/po-link-t13-XXXXXX)
cp apps/linux-host/src/workspaces.py "$folder/recover.py"
python3 "$folder/recover.py" prepare "$sig" gliff-1
systemd-run --user --unit=po-link-t13-recovery --on-active=30s \
  --timer-property=AccuracySec=1s --setenv=XDG_RUNTIME_DIR="$XDG_RUNTIME_DIR" \
  --collect /usr/bin/python3 "$folder/recover.py" recover "$sig" gliff-1
systemctl --user is-active po-link-t13-recovery.timer
```

Para pruebas del motor, el motor prepara el snapshot; armar el temporizador antes de abrir el canal y mantener la prueba acotada, con tiempo suficiente para terminar el motor antes de la recuperación independiente. Si falla el cierre, desde TTY (Ctrl+Alt+F3) o SSH de desarrollo, terminar la sesión de video y esperar que sus hilos de captura finalicen antes de retirar la salida. Identificar la sesión mediante `hyprctl instances`, configurar `XDG_RUNTIME_DIR=/run/user/$(id -u)` y usar la firma exacta del snapshot. Ejecutar:

```bash
python3 /ruta/po-link/apps/linux-host/src/workspaces.py recover '<firma-instancia>' gliff-1
```

El nombre de virtual correcto se encuentra en el snapshot del directorio de ejecución. Si la restauración falla, conservar el snapshot y consultar el error, `hyprctl monitors all` y el journal del temporizador. No eliminar la salida mientras el panel no esté verificado. El temporizador de ensayo no forma parte de una instalación permanente ni sustituye al futuro watchdog T16.

## Validación nativa

- Gliff upstream `fc8cb3bf7e940ac8820ca16efb3735c150283061`, parches T9, T10, T11 y T13 aplicados sobre el árbol fijado. Build Linux nativo `cargo build --locked --release -p gliff-server` exitoso (se descargaron crates de las versiones fijadas que faltaban en caché). `cargo test --offline --locked --release -p gliff-server -p hypr-capture -p hypr-input`: 49 + 23 + 22 pruebas aprobadas. Host `cargo build --offline --locked`, `cargo fmt --check`, `cargo clippy --offline --locked --all-targets -- -D warnings`, `cargo test --offline --locked`: correctos, seis pruebas aprobadas.
- Prueba directa con dos ventanas reales en dos workspaces (Brave y terminal de desarrollo), eDP-1 2880×1800@60.001, escala 2, workspace activo 2. Rechazó `enter` sin salida virtual antes de apagar panel. Creación 1440×900@60, traslado y panel deshabilitado verificados con IPC; recuperación normal y repetida correctas. Segundo ensayo: `enter` repetido exitoso y temporizador independiente `po-link-t13-independent` a 18 s restauró panel y snapshot; la recuperación posterior sin snapshot no realizó cambios.
- Fallo parcial simulado: tras preparar snapshot (la preparación duplicada fue rechazada), crear virtual y mover solo el primer workspace, ejecutar recuperación antes de apagar el panel. Dos identidades y PIDs, IDs originales y activo, modo/DPMS y cinco archivos comprobados byte a byte contra snapshot privado externo; repetición de recuperación exitosa. No se perdieron ventanas.
- Host TLS aislado con escucha en la IP Wi-Fi de Omarchy, sin modificar firewall. `tests/integration/t7-security.py` (21 comprobaciones), `t9-video-security.py` (10) y `t9-video-security.py --interactive` (10) pasaron, verificando pin, TLS 1.3, autorización, revocación y exclusión compartida. La prueba gráfica `tests/integration/t13-workspaces.py` conecta el probe nativo Gliff por un relay TCP loopback local al canal TLS autorizado, usando el motor GPU y decode GPU, sin credenciales en logs. Cubre 30 y 60 FPS, cambio nativo de modo, Dual420 y retorno de las aplicaciones tras cerrar el canal. Los primeros ensayos detectaron que el comprobador debía esperar la liberación del slot anterior y aceptar un reset del socket local tras el cierre normal del probe; se ajustó el comprobador y se repitió satisfactoriamente.
- Windows se verificó por SSH en la base Git y con árbol limpio; no se modificaron fuentes Windows ni se abrió una nueva sesión gráfica Windows. Foco, Alt+Tab, overlay y entradas reales Windows conservan la evidencia nativa aprobada H3. T13 es de entorno Linux y la prueba actual de video usa el probe local, no mide rendimiento Windows ni latencia física entrada a píxel.

### Ensayo final integrado

| Cap solicitado | Modo confirmado | Color | Cuadros después del warmup | FPS medidos | Gaps >100 ms | Cierre |
|---|---|---|---:|---:|---:|---|
| 30 | 1440×900 | Dual420 | 108 | 30,4 | 0 | Panel y dos ventanas restaurados |
| 60 | 900×1200 | Dual420 | 209 | 57,6 | 0 | Panel y dos ventanas restaurados |

Cada sesión empezó a 1920×1080 y cambió al modo solicitado; el cap 60 subió de 30 a 60 durante la adaptación inicial. Es una muestra corta local en GPU, no evidencia de 60 FPS sostenidos en máxima resolución. El comando usado, con el host aislado y temporizador activo, fue `PYTHONDONTWRITEBYTECODE=1 python tests/integration/t13-workspaces.py 192.168.68.58 <socket-privado>`. Logs privados en `/tmp/po-link-t13-complete-rhkDRK/host.log` y `probe.log`. SHA-256 host `41386f8f54ef33cf0b29b1de0fb12937cf7a32d57e6de4b01423cd965a7f5eb9`, Gliff Linux `041eae8605556688bb5f79ab8a06d8f12efa93c5e1dc6418e7a59b3dfd7c6d30`. El clon Windows conserva el SHA base; no se generó un binario Windows nuevo para T13.

Estado final verificado: únicamente eDP-1 2880×1800@60.001, escala 2, DPMS activo, workspace activo 2, dos ventanas en sus workspaces 1 y 2, cinco archivos iguales a snapshot anterior, `hyprctl configerrors` vacío. Snapshot eliminado, temporizadores/servicios de ensayo inactivos, puertos 48126/48127 libres. No hubo cambios de firewall ni instalación de servicios. H4 queda en progreso con T13 completada y revisión independiente prevista al cierre del hito.
