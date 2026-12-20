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

El descubrimiento emplea UDP 48126 hacia el broadcast dirigido de la subred (192.168.71.255 en este ejemplo). La IP manual y comprobación usan TCP 48126 hacia la dirección del host. Permitir ambos flujos exclusivamente desde el equipo de prueba mediante las reglas del firewall local que autorice el usuario. La escucha anuncia disponibilidad idle y la autenticación y el cifrado se incorporan en T7. Ctrl+C o SIGTERM liberan también las escuchas de red.

## Unidad de usuario

[po-link-host.service](systemd/po-link-host.service) define el servicio systemd de usuario, con directorio de ejecución privado, sin elevación de privilegios y parada con SIGTERM. La ruta prevista del binario es `~/.local/bin/po-link-host`. La integración de instalación y arranque automático queda para T19.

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
