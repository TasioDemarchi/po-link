# H4 · T16 — Recuperación

Fecha 2026-12-21. Base H4 `29e5fd668a10cba267b505c29073ba3b25f9efbe`; base T16 `09d03e03edfa247811158ad0f8b8c189c470e9b3`. Ambos clones limpios y sincronizados al comienzo. Omarchy 4.6.1, Hyprland 0.57.2, kernel 7.3.6-17-omarchy, Rust/Cargo 1.100.1; Windows build 26300, SDK .NET 10.0.405 y runtime Desktop 10.0.16. SSH estricto bidireccional con las identidades previamente fijadas. Se reutilizan los motores de T15, Gliff Linux upstream `fc8cb3bf7e940ac8820ca16efb3735c150283061` y Windows `46fed40bce8c18294b7330fc767c084b2d0d33cb`.

## Mecanismo

- Antes de conceder el canal interactivo se inicia y confirma `po-link-recovery.service` (unidad transitoria systemd de usuario independiente del cgroup del host). El host y el motor conservan la misma concesión de archivo; el motor tiene `PR_SET_PDEATHSIG=SIGKILL` para terminar si muere el host. La recuperación espera a que se libere la concesión, incluso si ambos procesos son terminados abruptamente. La unidad se reinicia ante fallo y reintenta restauración cuando el compositor vuelva a estar disponible. Las aperturas posteriores se rechazan mientras el watchdog se encuentre activo. El host exige el bloqueo exclusivo de video y recupera concesiones obsoletas durante el arranque.
- El snapshot T13 se guarda en `${XDG_STATE_HOME:-$HOME/.local/state}/po-link-workspaces` (0700), usando reemplazo atómico y `fsync` antes de intervenir el escritorio. El mismo helper habilita y verifica el panel físico, traslada los workspaces completos, verifica identidades de las ventanas supervivientes y restaura IDs, foco y archivos originales antes de completar la transacción. El virtual se retira después de verificar el modo y que no contenga ventanas. Ante fallo conserva el snapshot. Si se reinicia el compositor, los PIDs y direcciones previas no se pueden usar para identificar ventanas; el helper verifica el panel de la nueva instancia y recupera el estado de monitor persistente. No se promete recuperar aplicaciones que el sistema operativo haya terminado.
- La excepción de cierre de tapa de T14 se revoca al morir el transporte. El watchdog restaura el binding original y solicita bloqueo local si la tapa permanece cerrada. El inhibidor logind sigue vinculado al ciclo de vida del host y se libera automáticamente al morir o detenerse. La restauración puede continuar al reabrir la tapa cuando el SO vuelva a responder. No hay cambios persistentes de política energética.
- El relay TLS configura keepalive (5 s, intervalos de 2 s, tres sondas) y `TCP_USER_TIMEOUT=12000` ms. La pérdida silenciosa de red se detecta también con viewport pausado. El cliente Windows crea un Job Object de terminación al cierre antes de lanzar el renderer; el renderer y el puente pertenecen al job desde su creación. Si WPF muere abruptamente, el SO termina ambos procesos, libera la captura Win32 y cierra el canal. Las carpetas de sesión abandonadas se eliminan al próximo inicio exclusivo de WPF. Se mantiene la credencial DPAPI para una nueva autenticación.
- El socket Unix se protege con un archivo de bloqueo. El arranque puede eliminar el socket obsoleto cuando el bloqueo está libre, su propietario y tipo corresponden y una conexión devuelve `ECONNREFUSED`. Un socket activo o archivo ajeno se rechaza.

## Validación reproducible

Construir el host `cargo build --offline --locked` desde `apps/linux-host`. Usar el motor T15 fijado. Antes de abrir video, crear una carpeta privada para estado aislado y copiar `apps/linux-host/src/workspaces.py` como `recover.py`. Armar una unidad de respaldo de plazo suficiente, independiente del servicio y del watchdog sometidos a fallos:

```bash
systemd-run --user --unit=po-link-t16-matrix-fallback --on-active=150s \
  --timer-property=AccuracySec=1s --collect /usr/bin/bash -c \
  'systemctl --user stop po-link-t16-matrix; /usr/bin/python3 "$1" recover-pending "$2" gliff-1' \
  fallback "$folder/recover.py" "$HYPRLAND_INSTANCE_SIGNATURE"
systemctl --user is-active po-link-t16-matrix-fallback.timer
PYTHONDONTWRITEBYTECODE=1 python tests/integration/t16-recovery.py \
  192.168.68.59 "$folder/control.sock" "$PWD/apps/linux-host/target/debug/po-link-host" \
  /ruta/gliff-server po-link-t16-matrix
```

La matriz se vincula por TLS a una identidad aislada, abre el probe nativo, espera el traslado y aplica `SIGKILL` al motor, al host y al host con watchdog detenido deliberadamente. En cada caso compara las ventanas originales, los cinco archivos, el panel, el workspace activo, la ausencia de snapshot/concesiones y una nueva autenticación. El caso de reinicio exige observar el snapshot pendiente antes de iniciar el host. Para la prueba física añadir `lid-kill` y coordinar el cierre y reapertura con el usuario; adaptar el nombre de unidad y el plazo del respaldo. Para ensayo de bloqueo local se reutiliza `tests/integration/t14-lock.py`.

Windows se compiló en `D:\dev\po-link-t16-build`, copia aislada de las fuentes locales, manteniendo el clon `D:\dev\po-link` intacto. El comprobador `tests/integration/t16-recovery-windows.ps1` se ejecuta como tarea interactiva, usa WPF, puente y renderer T15 reales. Requiere vínculo aislado con DPAPI y permiso LAN temporal, y recibe marcadores `voluntary.go`, `abrupt.go` y `lan.go` después de verificar la recuperación Linux en cada fase. El corte físico debe mantener el enlace interrumpido hasta confirmar el retorno del panel. La opción `-ReconnectOnly` valida una nueva sesión empleando el mismo vínculo tras recuperar la red.

## Evidencia observada

| Escenario | Resultado |
|---|---|
| Desconexión voluntaria Windows, cap 30 | Renderer cerrado; puente ausente; panel y tres ventanas originales recuperados, binding de tapa liberado. |
| SIGKILL del cliente WPF minimizado, cap 60 | Job terminó renderer y puente; estadísticas de la pausa confirman cero teclas/botones, grab falso; Linux registró `ConnectionReset`, restauró panel, tres ventanas y cinco archivos; siguiente apertura autenticada exitosa. |
| Corte físico LAN | TCP dejó de recibir ACK; relay registró `TimedOut` a las 11:34:01; panel verificado antes de eliminar el virtual a las 11:34:02. Tres ventanas con mismos PIDs/workspaces y cinco hashes intactos; watchdog y concesiones finalizados. Nueva autenticación TLS desde Windows y rechazo de pin/token incorrectos; sesión cap 60 posterior con WPF y renderer reales exitosa. |
| SIGKILL motor Linux | La matriz observó snapshot, panel deshabilitado y watchdog activo antes del fallo. Panel, tres ventanas originales, cinco archivos y trámites obsoletos recuperados y nueva autenticación aprobada. |
| SIGKILL host Linux | Watchdog independiente restauró el escritorio, el motor terminó y se reinició host con misma identidad; nueva autenticación y recuperación de recursos aprobadas. |
| Reinicio con recuperación pendiente | Se detuvo primero el watchdog para reproducir un fallo combinado. Snapshot presente al reiniciar; el nuevo host recuperó el escritorio y eliminó concesiones obsoletas. El primer ensayo detectó directorios residuales; se corrigió el inicio y se repitió toda la matriz dos veces con éxito. |
| Regresión T13 | 30/60 FPS, Dual420, GPU, resize a 1440×900 y 900×1200, tres ventanas trasladadas y restauradas; 60 FPS: 239 cuadros/59,8 FPS, cero gaps >100 ms. |

Windows: los tres proyectos .NET compilaron con cero advertencias y errores; cuatro comprobaciones nativas de limpieza en salida normal, error, kill y fallo de arranque pasaron. El primer ensayo de reconexión después de cortar LAN esperó una reapertura automática y venció; se validó la autenticación por el comprobador nativo y luego una reapertura real con WPF reiniciado y la misma credencial. El guion incluye el flujo de reconexión manual T8 y opción de repetición de apertura. El registro de esta primera ejecución permanece conservado. La sesión T15 minimizada anterior y las regresiones aprobadas H3 conservan su evidencia de foco, cursor, overlay, DPI, color y cadencia. Linux: build, fmt, Clippy y 7 pruebas del host, incluidas restauración de socket tras SIGKILL; Gliff servidor/captura/input 49+23+22 pruebas aprobadas. Diez comprobaciones TLS de apertura interactiva con motor no disruptivo pasaron; los ensayos reales usaron TLS y pin fijado.

Evidencia privada Linux: `/tmp/po-link-t16-live-ZX1rDS` (probe), `/tmp/po-link-t16-matrix-final-kytat7` (matriz final), journal `po-link-t16-win.service`, `po-link-t16-matrix.service` y `po-link-recovery.service`. Windows: `D:\dev\po-link-t16-build\evidence` y `reconnect` (estadísticas, logs, marcadores). El clon Windows conserva la referencia Git base y árbol limpio. Vínculo y DPAPI revocados, tarea temporal retirada. El usuario confirmó retirada de excepción UFW y se observó `TCP blocked` desde Windows con escucha local activa.

### Tapa cerrada y bloqueo

La primera ventana de coordinación venció sin transición del sensor. El probe se terminó y el escritorio volvió al estado original. En la repetición, ACPI confirmó la tapa cerrada con el guard y salida virtual activos. Se terminó el motor con SIGKILL. El watchdog verificó el panel antes de retirar el virtual, completó restauración a las 11:40:13 y se observó `locked=true`, `sessionLocked=true`, `secure=true` mientras la tapa seguía cerrada. El usuario abrió la tapa, se confirmó panel activo, ventanas originales, cinco archivos, ausencia de snapshot/concesiones y autenticación válida. El usuario desbloqueó localmente.

En un ensayo posterior con tapa abierta, `t14-lock.py` solicitó bloqueo durante la sesión autenticada. Se terminó el transporte y ambas clases de apertura de video devolvieron `video_unavailable` mientras persistía el bloqueo seguro. Se preservó autenticación de control. El panel y workspaces originales se recuperaron y el host se detuvo. Evidencia en `/tmp/po-link-t16-lid-final-q3M4HP` y `/tmp/po-link-t16-lock-xUDpaj`, journal de las unidades respectivas.

### Identificación de binarios

| Binario | SHA-256 |
|---|---|
| Host Linux T16 final | `f0383a81e2183f380d198831da40202bc940a32201e6b3d6356e3d34785fabbc` |
| Gliff Linux T15 | `21fb1deb0c1b61e19bc0caa2441b2d671ba103290ea5bce4c275ad4f1b28a3a6` |
| Gliff Windows T15 | `75058aba93cb5bc1f65243b1272a610c311d3aa83875fc5a8db584418e57ba10` |
| WPF T16 | `67b6967cc3b18f4ef56fabf00075de91a49cb1989173957b14fbaa65b78cbdad` |
| Puente T16 | `300b1f4be05ac56effa67f231769150d012b42fd6a11791930015c87a3efe0e5` |

El host que atendió el corte LAN y cierre abrupto WPF fue la compilación previa a los ajustes menores de arranque y entorno, con el mismo relay, watchdog y mecanismos de terminación. No se registró su SHA-256 exacto antes de reconstruir. La regresión gráfica T13 anterior usó `1a79880e721064d0aee24d7c6a0c397ae6ca617c5a0002044d6d49244e17b26e`. La reapertura Windows posterior, matriz Linux final, tapa y bloqueo utilizaron la compilación final. La evidencia de reinicio de servicio corresponde al compositor activo. Un cierre de sesión completo o reinicio del SO no se ha probado físicamente; la rama de recuperación de otro compositor verifica su identidad y el panel, conserva el snapshot si falla y no atribuye identidades de ventanas del compositor anterior a la nueva sesión.

Se repitieron las pruebas del motor Windows con Rust/Cargo 1.99.1 nativo en el árbol T15 fijado, sin cambios de fuentes: 1343 de biblioteca y 35 de integración exitosas (`cargo +1.99.1 test --locked --offline -p gliff-windows`), log en `/tmp/po-link-t16-windows-rust.log`. Se comprobó que no existen carpetas Windows `po-link-video-*` después del reinicio de WPF y retirada de la sesión. La configuración de entrada local previamente aprobada se conservó.

### Cierre de H4 y estado final

Matriz adicional `/tmp/po-link-t16-devices-YoBuOM`: se exigió observar el teclado y puntero virtuales activos antes de cada uno de los tres fallos Linux y comprobar que el inventario de entrada volviera al original después. Los tres casos pasaron junto con identidades, archivos, panel y autenticación posterior. En Windows se comprobaron procesos descendientes, grab liberado y cero teclas/botones en las estadísticas disponibles de cierre y pausa. No se mantuvieron físicamente pulsadas teclas/botones en cada uno de los cinco fallos; la evidencia específica de teclas retenidas y liberación por foco del ensayo T12 continúa vigente. Se repitieron 21 comprobaciones TLS T7 sobre el host final con resultado PASS (`/tmp/po-link-t16-security-rJV1Jb/security.log`).

| Criterio H4 | Evidencia |
|---|---|
| T13: workspaces, panel y aplicaciones | T13 aprobada, regresión 30/60 Dual420, matriz T16 de restauración e identidades. |
| T14: tapa, política energética y acceso local | Ensayo ACPI con motor terminado, bloqueo confirmado y recuperación independiente, rechazo de video durante bloqueo manual. |
| T15: minimización y uso cotidiano | Validación de pausas y benchmark Enshrouded T15; fallo abrupto de WPF minimizado en T16. |
| T16: fallos previsibles, recuperación al reiniciar servicio | Matriz de cierre, corte LAN, kill de cliente/motor/host, reinicio con snapshot pendiente, repetición con dispositivos de entrada. |
| Revisión independiente obligatoria | Pendiente de revisión del working tree completo desde base H4. |

El estado final fue verificado con tapa abierta, Omarchy desbloqueado, eDP-1 como única salida a 2880×1800@60.001, escala 2, DPMS activo, workspace 2, tres ventanas originales, cinco archivos iguales, cinco inhibidores originales, sin concesiones/snapshot/recursos de las pruebas ni puertos 48126/48127 abiertos. Windows conserva el clon limpio, no quedan renderer, puente, tarea de ensayo ni vínculo temporal. H4 queda pendiente de revisión independiente, sin avanzar a T17 ni H5.
