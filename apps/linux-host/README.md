# po-link-host

Servicio de usuario Rust para Omarchy. T5 implementa el ciclo de vida local y el contrato [V1](../../protocol/v1/connection.md). T6 incorpora disponibilidad LAN opcional.

## Compilar y validar

Desde `apps/linux-host`, con Rust/Cargo 1.100.1:

```bash
cargo build --offline --locked
cargo fmt --check
cargo clippy --offline --locked --all-targets -- -D warnings
cargo test --offline --locked
```

El lockfile fija las dependencias. Los comandos offline requieren una caché de crates disponible. Las pruebas de proceso requieren permisos nativos para crear sockets Unix y enviar señales al proceso propio.

Para ejecutar en primer plano:

```bash
runtime_dir=$(mktemp -d)
printf '%s\n' "$runtime_dir/control.sock"
cargo run --offline --locked -- --socket "$runtime_dir/control.sock"
rmdir "$runtime_dir"
```

En otra terminal, mientras el servicio está activo, usar la ruta del directorio creado:

```bash
python3 - /ruta/al/control.sock <<'PY'
import socket
import sys

with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as client:
    client.connect(sys.argv[1])
    client.sendall(b'{"version":1,"type":"hello"}\n')
    print(client.makefile("rb").readline().decode().strip())
PY
```

Ctrl+C o SIGTERM detienen el servicio y retiran el socket. Un segundo proceso no puede reemplazar un socket existente.

## Disponibilidad LAN de desarrollo (T6)

La escucha de red se habilita explícitamente al ejecutar el servicio con una IPv4 privada y el prefijo real de la interfaz. Por ejemplo, para la interfaz Ethernet del entorno de pruebas:

```bash
runtime_dir=$(mktemp -d)
cargo run --offline --locked -- --socket "$runtime_dir/control.sock" --lan 192.168.68.59/22
rmdir "$runtime_dir"
```

El descubrimiento emplea UDP 48126 hacia el broadcast dirigido de la subred (192.168.71.255 en este ejemplo). La IP manual y comprobación usan TCP 48126 hacia la dirección del host. Permitir ambos flujos exclusivamente desde el equipo de prueba mediante las reglas del firewall local que autorice el usuario. La escucha anuncia disponibilidad idle. Ctrl+C o SIGTERM liberan también las escuchas de red.

## Vinculación segura (T7)

Crear un directorio privado para el estado cifrado del usuario y otro para el socket Unix de ejecución. Por ejemplo, para la interfaz Wi-Fi de Omarchy:

```bash
install -d -m 700 "$HOME/.local/state/po-link" "$XDG_RUNTIME_DIR/po-link"
cargo run --offline --locked -- --socket "$XDG_RUNTIME_DIR/po-link/control.sock" \
  --lan 192.168.68.58/22 --state-dir "$HOME/.local/state/po-link"
```

El estado persistente contiene la identidad TLS protegida por `systemd-creds --user` y el hash del token de la PC vinculada. Se agrega TCP 48127 para control TLS 1.3; permitir este flujo solo desde la PC de prueba. Desde otra terminal local o sesión SSH de desarrollo autorizada, con el servicio activo, solicitar consentimiento y comprobar el estado:

```bash
target/debug/po-link-host --socket "$XDG_RUNTIME_DIR/po-link/control.sock" --local pair_prepare
target/debug/po-link-host --socket "$XDG_RUNTIME_DIR/po-link/control.sock" --local pair_status
```

Ingresar la huella y código emitidos en el cliente Windows antes de que venza el código (120 s). Para revocar localmente:

```bash
target/debug/po-link-host --socket "$XDG_RUNTIME_DIR/po-link/control.sock" --local pair_revoke
```

Conservar el directorio de estado entre reinicios para mantener la identidad. La vinculación habilita autenticación del canal de control; los canales de video y entradas se integran en H3.

## Unidad de usuario

[po-link-host.service](systemd/po-link-host.service) define el servicio systemd de usuario, con directorio de ejecución privado, sin elevación de privilegios y parada con SIGTERM. T19 instala el binario y el motor en `~/.local/lib/po-link`, configura LAN explícita, estado privado y arranque en `graphical-session.target`. El plugin nativo `po-link.host` añade el icono de po-link a la barra superior de Omarchy y un panel gráfico para administrar el servicio y la vinculación local. El lanzador de aplicaciones abre el mismo panel. Consultar [instalación y desinstalación T19](../../docs/h5-t19-instalacion.md).

Para probar sin instalar una unidad persistente ni habilitar el arranque automático, desde este directorio:

```bash
systemd-run --user --unit=po-link-t5-validation \
  --property=Type=exec --property=RuntimeDirectory=po-link-t5-validation \
  --property=RuntimeDirectoryMode=0700 --property=UMask=0077 \
  --property=NoNewPrivileges=yes --property=TimeoutStopSec=5s \
  "$PWD/target/debug/po-link-host" --socket "$XDG_RUNTIME_DIR/po-link-t5-validation/control.sock"
systemctl --user status po-link-t5-validation
systemctl --user restart po-link-t5-validation
systemctl --user stop po-link-t5-validation
journalctl --user -u po-link-t5-validation --no-pager
```

La prueba local anterior puede consultar el socket de esta unidad. systemd elimina su directorio de ejecución al detenerla. El servicio permanece en estado idle hasta que se integren las tareas de conexión y video.

## Continuidad de workspaces (T13)

Las sesiones interactivas requieren el parche Gliff T13 descrito en [motor de video](../video-engine/README.md). El host incorpora el helper `src/workspaces.py`. Desde T16 se conserva un snapshot por instancia Hyprland en `${XDG_STATE_HOME:-$HOME/.local/state}/po-link-workspaces/`, dentro de un directorio privado y con escritura atómica y sincronizada. Una recuperación pendiente impide iniciar otro traslado. Si el cierre normal falla, recuperar localmente después de terminar el motor y sus hilos de captura siguiendo [el procedimiento T13](../../docs/h4-t13-workspaces.md). La unidad de usuario da 60 segundos para la parada ordenada y emplea `KillMode=mixed` para que el host pueda coordinar el cierre del motor antes de la terminación forzada del grupo. La unidad definitiva se instala mediante el procedimiento T19. Si el usuario redistribuye ventanas originales durante la sesión, la recuperación conserva los workspaces completos cuando es posible y restaura las restantes por dirección y PID.

## Energía y tapa (T14)

La unidad de usuario inicia el host con `--inhibit-lid`. En una ejecución de desarrollo explícita, usar el flag antes de `--socket` si se quiere probar esa política. El host utiliza `libsystemd` (systemd 262 en el equipo de referencia) para adquirir un descriptor de inhibición de logind `handle-lid-switch`, modo `block`. Liberar el descriptor restaura la política de logind previa; no se escriben archivos de configuración de energía. Si el inhibidor es solicitado y no se puede adquirir, el host informa el error y termina al iniciar.

El cierre de tapa sin bloqueo se limita a una sesión interactiva autenticada y con video ya activo. Antes de abrirla se verifica el binding Omarchy estándar completo en la versión Hyprland fijada, incluido el comando y sus opciones; las aperturas con Omarchy bloqueado se rechazan. Mantener la tapa abierta durante ensayos de detención y de recuperación local, salvo una prueba física coordinada. Para detalles y procedimiento de prueba independiente, consultar [T14](../../docs/h4-t14-energia-tapa.md).

### Recuperación T16

Antes de iniciar el motor interactivo el host arma `po-link-recovery.service`, una unidad transitoria del gestor systemd de usuario, con una concesión exclusiva mantenida por host y motor. El watchdog espera el cierre de esa concesión y recupera los snapshots pendientes mediante el mismo helper de T13. El motor termina al morir el host. Las aperturas de video esperan que termine la recuperación anterior. El servicio recupera el estado pendiente al arrancar y el socket de control obsoleto solamente si su bloqueo está libre y el socket rechaza conexiones. El snapshot se conserva cuando falla la restauración. Consultá [T16](../../docs/h4-t16-recuperacion.md) para el mecanismo y la evidencia.

## Vinculación por aprobación local

[Inscripción segura H5](../../docs/h5-vinculacion-aprobacion-local.md) añade `pair_enroll` exclusivamente local para transferir por canal administrativo verificado la huella y secreto de inscripción. Los dispositivos inscritos solicitan autorización mediante aviso nativo de Omarchy con Autorizar/Rechazar; el secreto no concede acceso y no debe mostrarse ni registrarse.

### Plugin de barra Omarchy

El instalador Linux registra el widget local en `~/.config/omarchy/plugins/po-link.host` y lo añade a la sección derecha de la barra mediante `omarchy bar put`. Desde una instalación existente de po-link, `./scripts/install-omarchy-plugin.sh install` incorpora el panel sin reinstalar el host; `uninstall` retira solo el plugin administrado y su acceso directo. El panel consulta el estado local mientras está abierto, inicia/detiene el servicio de usuario y solicita confirmación antes de revocar un vínculo. La aprobación de solicitudes Windows continúa mediante la notificación local autenticada. El control usa exclusivamente la unidad y socket locales existentes, sin nuevos privilegios, puertos ni secretos. La interfaz sigue el idioma y tema de Omarchy (catálogos español/inglés).

### T20 — cambios de red y publicación

`--lan` admite una lista de direcciones IPv4 privadas con prefijo separadas por comas, en orden de preferencia, por ejemplo `192.168.68.59/22,192.168.68.58/22`. Se elige una dirección configurada que esté asignada a una interfaz operativa y se conserva mientras esté disponible. Si desaparece, el host finaliza la sesión y systemd reintenta tras tres segundos, seleccionando una alternativa disponible. La recuperación independiente H4 sigue verificándose antes de abrir una nueva sesión. Las reglas UFW de cada interfaz se autorizan aparte.

El plugin permite publicar u ocultar el equipo del descubrimiento UDP. La selección se conserva mediante el marcador local `discovery-hidden` en el directorio de estado privado. Ocultarlo no detiene el servicio ni revoca la credencial; la dirección manual y TLS siguen accesibles.

## Portapapeles compartido H6 (T21)

El widget de po-link en la barra de Omarchy permite activar o pausar el permiso. El canal TLS separado admite texto UTF-8 y PNG. La lectura usa una única oferta de selección de Wayland mediante `ext_data_control_manager_v1`, disponible en Hyprland 0.57.2; la escritura local conserva `wl-copy` del paquete wl-clipboard. Una captura reemplazada, incompleta o fuera de plazo cierra el canal para volver a establecer una referencia inicial fiable. Una captura local que excede el límite de transferencia de bytes o píxeles se omite y permite continuar recibiendo cambios del cliente. El servicio lo mantiene deshabilitado por defecto. Para administrar el permiso del vínculo actual desde Omarchy:

```bash
host="$HOME/.local/lib/po-link/po-link-host"
socket="$XDG_RUNTIME_DIR/po-link/control.sock"
"$host" --socket "$socket" --local clipboard_status
"$host" --socket "$socket" --local clipboard_enable
"$host" --socket "$socket" --local clipboard_disable
```

Revocar el vínculo invalida el permiso, y un nuevo vínculo requiere habilitarlo otra vez. El canal es independiente de video y comprueba el estado de bloqueo de Omarchy. Los contenidos se mantienen en memoria; el gestor local de portapapeles puede conservar los ítems según su configuración. [Contrato](../../protocol/v1/connection.md#portapapeles-h6) y [plan](../../docs/h6-portapapeles.md).


## Portapapeles de archivos H7 (T25)

El servicio Linux incorpora un canal TLS adicional en el mismo puerto, con permiso por vínculo independiente y subordinado a H6. Desde la configuración habitual del host (una vez instalado el hito completo):

```bash
host="$HOME/.local/lib/po-link/po-link-host"
socket="$XDG_RUNTIME_DIR/po-link/control.sock"
"$host" --socket "$socket" --local clipboard_files_status
"$host" --socket "$socket" --local clipboard_files_enable
"$host" --socket "$socket" --local clipboard_files_cancel
"$host" --socket "$socket" --local clipboard_files_disable
```

El widget permite activar, pausar y cancelar, y muestra progreso en porcentajes y estados acotados. Se admite hasta 1 GiB de archivos regulares por lote (máximo 100), con caché privada `clipboard-files` bajo `--state-dir`, cuota de 2 GiB y retención temporal. El host omite corte, archivos especiales y ofertas sensibles. El cliente Windows necesita T26 para utilizar el canal. El [contrato](../../protocol/v1/connection.md#portapapeles-de-archivos-h7-t24t25) y el [plan H7](../../docs/h7-portapapeles-archivos.md) detallan las garantías, las pruebas aisladas y la validación pendiente.
