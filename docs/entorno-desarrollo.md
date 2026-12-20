# Entorno de desarrollo y red local

Los equipos de desarrollo tienen reservas DHCP configuradas mediante Address Reservation en el TP-Link Deco 6E del usuario.

| Equipo | Conexión habitual | IP LAN reservada |
|---|---|---|
| PC Gaming (Windows) | Ethernet | `192.168.68.54` |
| Notebook Omarchy (Linux) | Wi-Fi | `192.168.68.58` |

## Acceso durante el desarrollo

- Windows: repositorio `D:\dev\po-link`.
- Omarchy: repositorio `/home/tachi/dev/po-link`, destino SSH `tachi@192.168.68.58`, puerto `22`.
- En Windows se configuró durante H1/T3 el alias SSH `po-link-h1-omarchy`, reutilizado para el acceso permanente. La clave privada Ed25519 de desarrollo y la identidad verificada del host se conservan fuera del repositorio, en el directorio `.ssh` del usuario de Windows. La huella de host está fijada en `known_hosts_po_link_omarchy`, con `StrictHostKeyChecking=yes`.
- Desde el 2026-12-20, el acceso permanente reemplaza la unidad transitoria `po-link-t3-ssh.service` de 24 horas. `sshd.service` está habilitado para el arranque, activo, con `Transient=no` y `RuntimeMaxUSec=infinity`. La escucha observada es exclusivamente `192.168.68.58:22` por IPv4.

### Configuración aplicada en Omarchy

Según la configuración y las verificaciones locales registradas por Codex Omarchy:

- `/etc/ssh/sshd_config.d/00-po-link-windows.conf` permite únicamente `tachi` desde `192.168.68.54` con autenticación de clave pública; prohíbe contraseña, interacción de teclado para autenticación, acceso root y reenvíos.
- `/etc/ssh/po-link-windows.authorized_keys` contiene la clave pública de desarrollo autorizada, con restricción por IP. Se deshabilitó `AuthorizedKeysCommand`.
- UFW habilitado permite TCP/22 desde `192.168.68.54` a `192.168.68.58` por `wlp194s0` y deniega las otras conexiones SSH IPv4/IPv6. No se modificó el router ni se abrió un puerto WAN durante la configuración.
- El drop-in `/etc/systemd/system/sshd.service.d/po-link-network.conf` establece la dependencia de UFW y reintentos de arranque para esperar la disponibilidad de la dirección Wi-Fi.

El detalle de la configuración y revocación se encuentra en [ssh-desarrollo.md](ssh-desarrollo.md).

### Verificación desde Windows (2026-12-20)

```powershell
& 'C:\Program Files\Git\usr\bin\ssh.exe' -o BatchMode=yes -o StrictHostKeyChecking=yes po-link-h1-omarchy 'hostname; whoami'
```

Resultado: código 0, host `omarchy-dev`, usuario `tachi`. `SSH_CONNECTION` confirmó origen `192.168.68.54` y destino `192.168.68.58:22`. La identidad Ed25519 del servidor coincide con la verificada durante T3 (`SHA256:Abq7NKHUjqOcCU9XVMjxK7OSoYS57GgnEmHG3FuOfco`). Se trasladó la huella fijada desde la carpeta temporal a `.ssh` y se repitió la conexión satisfactoriamente.

Prueba negativa desde Windows con `PubkeyAuthentication=no` y preferencia de contraseña/interacción: `Permission denied (publickey)`, código 255, sin enviar contraseñas.

Tras el reinicio físico de Omarchy del 2026-12-20 a las 02:14:02 (-03), se repitieron ambas pruebas desde Windows con éxito: autenticación por clave (código 0), rechazo sin clave (código 255) e identidad del servidor conservada. `sshd.service` volvió a estado activo a las 02:15:39, con escucha exclusivamente en `192.168.68.58:22`. El alias funciona con la clave vigente tras reiniciar. No se probó el rechazo desde un tercer equipo; la restricción de firewall consta en las verificaciones locales de Omarchy.

Estas direcciones corresponden al entorno de pruebas de po-link. Registrar el medio de red efectivo en cada prueba conjunta y utilizar las direcciones reservadas como destinos manuales cuando sea necesario.
