# Acceso SSH de desarrollo entre Windows y Omarchy

Fecha de configuración: 2026-12-20. Omarchy 4.6.1, OpenSSH 10.6p2-1, UFW 0.36.2-7. Este acceso administra el equipo durante el desarrollo de po-link.

## Conexión

| Dato | Valor |
|---|---|
| Notebook Omarchy (Wi-Fi) | `192.168.68.58`, interfaz `wlp194s0` |
| Notebook Omarchy (Ethernet) | `192.168.68.59`, interfaz `enp195s0` |
| PC Windows (Ethernet) | `192.168.68.54` |
| Usuario | `tachi` |
| Puerto | `22/tcp` |
| Destinos | `tachi@192.168.68.58` (Wi-Fi), `tachi@192.168.68.59` (Ethernet) |
| Huella de host Ed25519 | `SHA256:Abq7NKHUjqOcCU9XVMjxK7OSoYS57GgnEmHG3FuOfco` |
| Huella de clave pública del cliente Windows | `SHA256:GTpsxl6MsamQ5mPWn4CgY19EiK7oUB4b0tkj4ZKDzlg` |

Las direcciones cuentan con reservas DHCP en el Deco. La identidad Ed25519 del servidor es la misma utilizada durante T3. Desde Windows, usar la clave privada correspondiente a `po-link-h1-windows` y verificar la huella del servidor al conectar por primera vez:

```powershell
ssh -o IdentitiesOnly=yes -i <ruta-a-la-clave-privada> tachi@192.168.68.58
ssh -o IdentitiesOnly=yes -i <ruta-a-la-clave-privada> tachi@192.168.68.59
```

## Configuración aplicada

- `/etc/ssh/sshd_config.d/00-po-link-windows.conf` configura OpenSSH para escuchar exclusivamente en `192.168.68.58:22` y `192.168.68.59:22` por IPv4 y aceptar solamente `tachi` desde `192.168.68.54`. Requiere clave pública, deshabilita contraseña, autenticación interactiva, root y reenvío de conexiones. Se usa únicamente el host key Ed25519 existente.
- `/etc/ssh/po-link-windows.authorized_keys` contiene exclusivamente la clave de Windows autorizada durante T3, restringida por IP (`from="192.168.68.54"`) y con `restrict,pty`. El archivo y la configuración pertenecen a root. Se deshabilita `AuthorizedKeysCommand` para impedir que una clave adicional registrada en systemd-userdb conceda acceso.
- `/etc/systemd/system/sshd.service.d/po-link-network.conf` configura la dependencia de UFW, el orden respecto a NetworkManager y un intervalo de reintento de cinco segundos. Como la dirección reservada puede llegar después de iniciar `sshd`, el `Restart=always` de la unidad de distribución permite recuperarse cuando Wi-Fi esté disponible.
- `sshd.service` permanece habilitado para el arranque. Se detuvo y eliminó la unidad transitoria `po-link-t3-ssh.service`, incluida su regla de firewall temporal.
- UFW permanece activo, habilitado y con política entrante por defecto de denegación. Se agregaron las reglas persistentes IPv4 en este orden y la denegación IPv6 del puerto 22. Las demás reglas existentes se conservaron.

```text
ALLOW IN  192.168.68.54 -> 192.168.68.59:22/tcp on enp195s0  # po-link-windows-ssh-ethernet
ALLOW IN  192.168.68.54 -> 192.168.68.58:22/tcp on wlp194s0  # po-link-windows-ssh
DENY IN   Anywhere -> 22/tcp                             # po-link-deny-other-ssh
DENY IN   Anywhere (v6) -> 22/tcp                         # po-link-deny-other-ssh
```

El servicio escucha en las dos direcciones LAN y el firewall únicamente permite la IP Windows en las interfaces correspondientes. No se modificó el router ni se abrió un puerto WAN. No se inspeccionó la configuración del router desde Omarchy.

Referencias: [sshd_config(5)](https://man.openbsd.org/sshd_config.5), [UFW](https://manpages.ubuntu.com/manpages/resolute/man8/ufw.8.html).

## Validación local realizada

- `sshd -t` pasó antes y después de activar el servicio.
- `sshd -T -C user=tachi,host=windows,addr=192.168.68.54,laddr=192.168.68.58,lport=22` confirmó la configuración efectiva: una sola dirección de escucha, una sola clave de host, usuario/IP admitidos, autenticación `publickey`, contraseña e interacción deshabilitadas, acceso root deshabilitado, archivo de clave dedicado, `AuthorizedKeysCommand none` y reenvíos deshabilitados.
- `systemctl is-active sshd.service` devolvió `active`. `systemctl is-enabled sshd.service ufw.service` devolvió `enabled` para ambos. La unidad temporal devolvió `LoadState=not-found`, `ActiveState=inactive`.
- `ss -lnt 'sport = :22'` mostró una sola escucha en `192.168.68.58:22`. `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` y `ssh-keyscan -T 5 -t ed25519 192.168.68.58 | ssh-keygen -lf /dev/stdin` dieron la huella idéntica indicada arriba.
- `ufw status numbered` confirmó la excepción Windows primero y la denegación de otras conexiones IPv4 e IPv6. Se comprobó la eliminación de la regla temporal.
- Un intento local SSH con verificación estricta de la huella, autenticación por clave desactivada y preferencia por contraseña/interactiva recibió `Permission denied (publickey)` y código 255.

## Validación desde Windows y tras reiniciar Omarchy

El 2026-12-20 se realizó la conexión con la clave existente, el alias `po-link-h1-omarchy` y comprobación estricta de la identidad del servidor. Desde Windows:

```powershell
& 'C:\Program Files\Git\usr\bin\ssh.exe' -o BatchMode=yes -o StrictHostKeyChecking=yes po-link-h1-omarchy 'hostname; whoami'
```

La conexión devolvió `omarchy-dev`, `tachi` y código 0, con la dirección origen `192.168.68.54`. Se guardó la huella fijada en el directorio `.ssh` de Windows (`known_hosts_po_link_omarchy`) para conservarla entre reinicios y se verificó nuevamente el acceso.

Tras reiniciar Omarchy a las 02:14:02 (-03), Windows volvió a autenticarse con la misma clave e identidad. La unidad `sshd.service` estaba habilitada, no transitoria, activa desde las 02:15:39 y con `RuntimeMaxUSec=infinity`. La escucha en TCP/22 permanecía en `192.168.68.58`. El intento desde Windows con `PubkeyAuthentication=no` y preferencia por contraseña/interactiva devolvió `Permission denied (publickey)` y código 255. La restricción del firewall está verificada en la configuración local de Omarchy; no se realizó un intento desde un tercer equipo. Los datos del entorno de desarrollo están en [entorno-desarrollo.md](entorno-desarrollo.md).

## Ampliación a Ethernet (2026-12-20)

Con Wi-Fi y Ethernet activas simultáneamente, se agregó `ListenAddress 192.168.68.59` y la excepción UFW de `enp195s0` exclusivamente para `192.168.68.54`. Se validó `sshd -t` antes y después de recargar el servicio. La comparación de `sshd -T` confirmó que las dos direcciones de escucha fueron el único cambio efectivo en OpenSSH. El hash del archivo de clave autorizada y el de la clave pública del host coincidieron con la línea base. `ss -lnt 'sport = :22'` mostró ambas direcciones, `ssh-keyscan` presentó la misma huella Ed25519 en las dos y `iptables -S ufw-user-input` confirmó las dos excepciones por IP/interfaz antes de la denegación general. `sshd.service` sigue activo y habilitado. Si una interfaz adquiere su dirección después de arrancar el daemon, comprobar la escucha y recargarlo con `sudo systemctl reload sshd.service` cuando la dirección esté disponible.

Validación posterior desde Windows: el usuario proporcionó la huella Ed25519 para ambas conexiones y se verificó por SSH estricto que era la misma identidad fijada previamente. Se comprobó la conexión efectiva con clave a `192.168.68.58` y a `192.168.68.59`, ambas con origen `192.168.68.54`, usuario `tachi`, host `omarchy-dev`, código 0. En ambas IP el intento con `PubkeyAuthentication=no` y preferencia de contraseña/interacción resultó `Permission denied (publickey)`, código 255. `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` devolvió `SHA256:Abq7NKHUjqOcCU9XVMjxK7OSoYS57GgnEmHG3FuOfco`. El comando con alias y `HostName`/`HostKeyAlias` para acceder por Ethernet quedó documentado en [entorno-desarrollo.md](entorno-desarrollo.md).

## Revocación del acceso

Ejecutar localmente en Omarchy. Vaciar el archivo de claves autorizado impide nuevos accesos con esa clave. Detener y deshabilitar el servicio, y quitar la excepción UFW de Windows:

```bash
sudo truncate -s 0 /etc/ssh/po-link-windows.authorized_keys
sudo systemctl disable --now sshd.service
sudo ufw delete allow in on wlp194s0 from 192.168.68.54 to 192.168.68.58 port 22 proto tcp
sudo ufw delete allow in on enp195s0 from 192.168.68.54 to 192.168.68.59 port 22 proto tcp
```

Si existe una sesión SSH ya autenticada, listar `loginctl list-sessions` y verificar cada sesión candidata con `loginctl show-session ID -p Name -p Remote -p RemoteHost`. Terminar únicamente la sesión remota de `tachi` desde `192.168.68.54` con `sudo loginctl terminate-session ID`. Verificar que no quedan conexiones activas a SSH con `ss -tn state established 'sport = :22'`.

Comprobar el resultado:

```bash
systemctl is-active sshd.service
systemctl is-enabled sshd.service
sudo ufw status numbered
ss -lnt 'sport = :22'
```

Se espera servicio inactivo y deshabilitado, ausencia de las excepciones Windows y ninguna escucha en el puerto 22. Se conserva la denegación UFW del puerto 22, la configuración restrictiva y la identidad Ed25519 para una futura autorización explícita.


## Acceso permanente desde Omarchy hacia Windows (T8)

El usuario autorizó esta conexión de desarrollo para automatizar comprobaciones Windows desde Omarchy. Windows OpenSSH Server quedó configurado por Codex Windows y reportado como limitado por firewall a 192.168.68.58 y 192.168.68.59. Desde Omarchy se comprobó `sshd` Running con inicio Auto y escucha 192.168.68.54:22. La consulta de reglas inbound Allow TCP/22 activas devolvió únicamente `po-link-ssh-allow-omarchy`, destino 192.168.68.54 y orígenes 192.168.68.58 y 192.168.68.59. Ambas rutas permitieron autenticación por clave pública dedicada y comprobación estricta de host.

- Destino: `tachii-4gaming@192.168.68.54`, puerto 22, host DESKTOP-87TUUP2.
- Identidad Ed25519 Windows cotejada con la huella comunicada por el usuario: `SHA256:vT0JHdC/rZ4p4BUiN+Azhjsoc68QfokSqpTTcOFn8uw`. Archivo dedicado `~/.ssh/known_hosts_po_link_windows`.
- Clave Ed25519 privada exclusiva de Omarchy, fuera de Git y modo 0600: `~/.ssh/po_link_windows`. Huella pública: `SHA256:GLhsBcxdoTgcQxpgBKG3lDmWAYjQONLyhRXePsLCOUI`. El cliente OpenSSH informó ausencia de intercambio poscuántico en el servidor Windows; se verificó la identidad fijada.

```bash
ssh -i ~/.ssh/po_link_windows -o IdentitiesOnly=yes -o BatchMode=yes   -o StrictHostKeyChecking=yes -o UserKnownHostsFile=~/.ssh/known_hosts_po_link_windows   -o HostKeyAlgorithms=ssh-ed25519 tachii-4gaming@192.168.68.54
```

El acceso permite ejecutar compilaciones y comprobaciones de forma remota. Para pruebas gráficas WPF se utilizó una tarea temporal de ejecución interactiva del usuario Windows y se eliminó después de validar; la sesión SSH ordinaria no representó la sesión gráfica. El mecanismo SSH es exclusivamente infraestructura de desarrollo. Se conserva el acceso inverso Windows→Omarchy documentado arriba.
