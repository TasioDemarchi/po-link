# Entorno de desarrollo y red local

Los equipos de desarrollo utilizan direcciones LAN del TP-Link Deco 6E del usuario. Windows y Omarchy por Wi-Fi tienen reservas DHCP configuradas mediante Address Reservation. La interfaz Ethernet de Omarchy recibió la dirección observada durante las pruebas T4.

| Equipo | Conexión | IP LAN |
|---|---|---|
| PC Gaming (Windows) | Ethernet | `192.168.68.54` |
| Notebook Omarchy (Linux) | Wi-Fi | `192.168.68.58` |
| Notebook Omarchy (Linux) | Ethernet (`enp195s0`, 1 Gbps verificado) | `192.168.68.59` |

## Acceso durante el desarrollo

- Windows: repositorio `D:\dev\po-link`.
- Omarchy: repositorio `/home/tachi/dev/po-link`, destinos SSH `tachi@192.168.68.58` (Wi-Fi) y `tachi@192.168.68.59` (Ethernet), puerto `22`.
- En Windows se configuró durante H1/T3 el alias SSH `po-link-h1-omarchy`, reutilizado para el acceso permanente. La clave privada Ed25519 de desarrollo y la identidad verificada del host se conservan fuera del repositorio, en el directorio `.ssh` del usuario de Windows. La huella de host está fijada en `known_hosts_po_link_omarchy`, con `StrictHostKeyChecking=yes`.
- Desde el 2026-12-20, el acceso permanente reemplaza la unidad transitoria `po-link-t3-ssh.service` de 24 horas. `sshd.service` está habilitado para el arranque, activo, con `Transient=no` y `RuntimeMaxUSec=infinity`. La escucha inicial era `192.168.68.58:22`; tras la ampliación por Codex Omarchy se verificaron ambas direcciones IPv4, `192.168.68.58:22` y `192.168.68.59:22`.

### Configuración aplicada en Omarchy

Según la configuración y las verificaciones locales registradas por Codex Omarchy:

- `/etc/ssh/sshd_config.d/00-po-link-windows.conf` permite únicamente `tachi` desde `192.168.68.54` con autenticación de clave pública; prohíbe contraseña, interacción de teclado para autenticación, acceso root y reenvíos.
- `/etc/ssh/po-link-windows.authorized_keys` contiene la clave pública de desarrollo autorizada, con restricción por IP. Se deshabilitó `AuthorizedKeysCommand`.
- UFW habilitado permite TCP/22 desde `192.168.68.54` a `192.168.68.58` por `wlp194s0` y a `192.168.68.59` por `enp195s0`, y deniega las otras conexiones SSH IPv4/IPv6. No se modificó el router ni se abrió un puerto WAN durante la configuración de SSH.
- El drop-in `/etc/systemd/system/sshd.service.d/po-link-network.conf` establece la dependencia de UFW y reintentos de arranque para esperar la disponibilidad de la red.

El detalle de la configuración y revocación se encuentra en [ssh-desarrollo.md](ssh-desarrollo.md).

### Verificación desde Windows (2026-12-20)

```powershell
& 'C:\Program Files\Git\usr\bin\ssh.exe' -o BatchMode=yes -o StrictHostKeyChecking=yes po-link-h1-omarchy 'hostname; whoami'
```

Resultado: código 0, host `omarchy-dev`, usuario `tachi`. `SSH_CONNECTION` confirmó origen `192.168.68.54` y destino `192.168.68.58:22`. La identidad Ed25519 del servidor coincide con la verificada durante T3 (`SHA256:Abq7NKHUjqOcCU9XVMjxK7OSoYS57GgnEmHG3FuOfco`). Se trasladó la huella fijada desde la carpeta temporal a `.ssh` y se repitió la conexión satisfactoriamente.

Prueba negativa desde Windows con `PubkeyAuthentication=no` y preferencia de contraseña/interacción: `Permission denied (publickey)`, código 255, sin enviar contraseñas.

Tras el reinicio físico de Omarchy del 2026-12-20 a las 02:14:02 (-03), se repitieron ambas pruebas desde Windows con éxito: autenticación por clave (código 0), rechazo sin clave (código 255) e identidad del servidor conservada. `sshd.service` volvió a estado activo a las 02:15:39, con escucha exclusivamente en `192.168.68.58:22`. El alias funciona con la clave vigente tras reiniciar. No se probó el rechazo desde un tercer equipo; la restricción de firewall consta en las verificaciones locales de Omarchy.

### Acceso Ethernet verificado durante T4 (2026-12-20)

La identidad Ed25519 proporcionada por Codex Omarchy y el usuario coincide para ambos destinos (`SHA256:Abq7NKHUjqOcCU9XVMjxK7OSoYS57GgnEmHG3FuOfco`). Se verificó directamente por SSH estricto con la huella fijada y `ssh-keygen -lf` en el host. Desde Windows se utilizó el alias existente con destino Ethernet explícito y el identificador de host previamente verificado:

```powershell
& 'C:\Program Files\Git\usr\bin\ssh.exe' -o HostName=192.168.68.59 -o HostKeyAlias=192.168.68.58 -o BatchMode=yes -o StrictHostKeyChecking=yes po-link-h1-omarchy 'echo "$SSH_CONNECTION"; hostname; whoami'
```

Ambas direcciones aceptaron la clave autorizada desde Windows (origen `192.168.68.54`, usuario `tachi`, código 0) y rechazaron el intento sin clave (código 255). Durante Gliff se comprobó el socket TCP con dirección local `192.168.68.59:22`, la ruta `enp195s0` de retorno a Windows, carrier activo y enlace negociado de 1000 Mbit/s. La configuración de acceso directo por Wi-Fi queda disponible para otras pruebas. El alias y el archivo de identidades ya existentes en Windows se reutilizaron sin cambios persistentes.

Estas direcciones corresponden al entorno de pruebas de po-link. Registrar el medio de red efectivo en cada prueba conjunta y utilizar las direcciones reservadas como destinos manuales cuando sea necesario.


### Acceso desde Omarchy a Windows (T8)

El servidor OpenSSH de Windows escucha en 192.168.68.54:22 y se verificó inicio automático y acceso desde ambas interfaces Omarchy mediante clave dedicada y huella fijada. Usuario SSH `tachii-4gaming`. Los detalles y el comando con verificación estricta están en [ssh-desarrollo.md](ssh-desarrollo.md#acceso-permanente-desde-omarchy-hacia-windows-t8). La consulta remota de reglas activas confirmó la excepción TCP/22 `po-link-ssh-allow-omarchy`, restringida a 192.168.68.58 y 192.168.68.59.
