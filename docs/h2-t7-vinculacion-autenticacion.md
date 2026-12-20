# H2 · T7 — Vinculación y autenticación

Estado: completada. Base común `6cd4ae202ba724c410d3b39afadf8bfbba8953c3`. Ambos clones sincronizados y limpios al iniciar.

## Diseño de integración

T6 mantiene el anuncio de disponibilidad V1 en UDP/TCP 48126 como información pública sin identidad verificada. T7 introduce un canal de control TLS 1.3 en TCP 48127. El descubrimiento únicamente permite seleccionar el destino. Cualquier operación de vinculación, autenticación y revocación remota se realiza por TLS. Se conserva el framing JSON/UTF-8/LF y los límites del contrato V1.

La identidad del host es un certificado autofirmado generado en Omarchy. El usuario obtiene su huella SHA-256 desde la terminal local a través del socket Unix privado de T5 y la ingresa en Windows antes de transmitir credenciales. Windows valida que el certificado presentado durante TLS coincida exactamente con la huella esperada, además de comprobar la autenticidad criptográfica de la negociación con la implementación TLS del sistema. Una huella distinta provoca rechazo; la IP puede cambiar y no constituye identidad.

El consentimiento local se expresa mediante la generación deliberada de un código aleatorio de 128 bits, de un solo uso, con vencimiento breve. En el cliente, el usuario ingresa dicho código y la huella obtenidos localmente. Windows genera su propia credencial aleatoria de 256 bits y la transmite al host exclusivamente por TLS con identidad verificada. Omarchy conserva el hash de la credencial y rechaza peticiones sin prueba de posesión; Windows almacena la credencial con DPAPI de usuario. La vinculación activa será única y podrá revocarse mediante el socket Unix privado o una solicitud autenticada desde Windows. La clave TLS de Omarchy se protege mediante `systemd-creds --user`. El código de consentimiento existe únicamente en memoria y se invalida al vencer, consumirse o reemplazarse. Ningún secreto se incluye en los anuncios, argumentos de procesos o registros.

La prueba de autenticación verifica la identidad de ambos extremos y la disponibilidad del servicio sin iniciar transmisión. T8 implementará conexión y reconexión autorizadas. Los canales de streaming y entradas que se integren en H3 requieren cifrado y autenticación compatibles con la decisión H1 y revisión independiente de H2.

Dependencias autorizadas y fijadas en Cargo.lock: [rustls 0.23.49](https://crates.io/crates/rustls), TLS 1.3 con proveedor AWS-LC 1.20.0, [rcgen 0.14.12](https://docs.rs/crate/rcgen/0.14.12), Ring 0.17.14 y Subtle 2.6.1. Rustls marca su proveedor Ring como obsoleto en esta versión; se reemplazó por AWS-LC para TLS y se conservó Ring para la generación del certificado, aleatoriedad y SHA-256. La compilación nativa offline y Clippy pasaron. Los metadatos Cargo verificaron licencias permisivas: Rustls Apache-2.0/ISC/MIT, rcgen MIT/Apache-2.0, Ring Apache-2.0 e ISC, Subtle BSD-3-Clause, AWS-LC ISC/Apache-2.0 y componentes MIT/BSD. Los avisos transitivos completos de distribución corresponden a T19. .NET WPF emplea [SslStream](https://learn.microsoft.com/en-us/dotnet/api/system.net.security.sslstream) y DPAPI de usuario.

## Contrato de control V1

Identidad y consentimiento se obtienen exclusivamente del proceso local por el socket Unix privado. Las operaciones de red solo están disponibles tras establecer TLS 1.3 con el certificado fijado por SHA-256 y nombre `po-link-host`. Se intercambia una solicitud JSON terminada en LF y una respuesta JSON terminada en LF por conexión. Los códigos y credenciales se representan como hexadecimal ASCII, 32 y 64 caracteres respectivamente. Las solicitudes incluyen únicamente estos campos:

| Solicitud | Campos adicionales a `version: 1` y `type` | Respuesta exitosa (`version: 1`, `type`) |
|---|---|---|
| `pair` | `pair_code`, `client_token` | `paired` |
| `authenticate` | `client_token` | `authenticated` |
| `revoke` | `client_token` | `revoked` |

La respuesta de error usa `version: 1`, `type: "error"` y `code` estable. Se consideran `pairing_denied` para consentimiento inválido o caducado, `already_linked` para vínculo activo y `unauthorized` para credencial no autorizada o revocada. Se conservan los errores de framing, versión, tipo y tamaño de T5. La respuesta de red nunca incluye código de vinculación, credencial ni detalles sensibles. El contrato definitivo está en [connection.md](../protocol/v1/connection.md).

## Evidencia inicial

- `git pull --ff-only` ejecutado por SSH en Omarchy desde árbol limpio, convergencia al commit común y árbol limpio posterior verificados.
- Windows 26H2, build 26300, SDK 10.0.405, Desktop Runtime 10.0.16 con `System.Security.Cryptography.ProtectedData.dll` disponible.
- Omarchy Linux 7.3.6-17, Rust/Cargo 1.100.1, Hyprland 0.57.2 y panel eDP-1 activo.
- `systemd-creds --user` cifró y descifró un valor de prueba en un directorio temporal privado, con coincidencia exacta y limpieza posterior. No se generaron credenciales de producción durante la comprobación.
- La caché Cargo nativa no contenía rustls ni rcgen; el usuario autorizó descargar las versiones fijadas y sus transitivas. Cargo.lock se generó nativamente en Omarchy.

## Evidencia de validación (2026-12-20)

Los casos se realizaron en la LAN real, Windows Ethernet 192.168.68.54 y Omarchy Wi-Fi 192.168.68.58. Se utilizó una unidad systemd transitoria con `NoNewPrivileges=yes`, directorio de ejecución 0700, estado de prueba separado, y reglas UFW restringidas al equipo Windows. Omarchy mantuvo su clon limpio en el commit base y compiló las fuentes copiadas temporalmente por SSH.

- Hash SHA-256 del binario final Omarchy: `eb3732e8fe40286a5ce1e72421a62bcaf9594a222e98f32bcc6608f66bedde22`.
- Hash SHA-256 del binario final WPF (DLL): `48f7370075ed687db36220e67061006d1b90fed1ebd397b289178025102335d8`.
- Hash SHA-256 Cargo.lock: `7e49712f6bbb6a86f63733b67aef1b43d135dcd8bdc343af2c39e4dd3d0827d3`.
- Linux: `cargo fmt --check`, `cargo build --locked --offline`, `cargo clippy --locked --offline --all-targets -- -D warnings`, `cargo test --locked --offline`: seis pruebas exitosas (cuatro unitarias, dos de proceso). Incluyen código erróneo, expira­ción y codificación hexadecimal estricta, además de las cuatro pruebas de T5.
- Windows: `dotnet restore`, `dotnet build --no-restore` (cero errores/advertencias), `dotnet test --no-build` (sin proyecto unitario WPF), `dotnet run --project PoLink.Windows/PoLink.Windows.csproj --no-build`, desde `apps/windows-client`. Se compiló además el comprobador de integración WPF-link con el mismo código de red y almacenamiento.

| Caso | Resultado |
|---|---|
| Descubrimiento y disponibilidad T6 | Correcto desde la ventana WPF real |
| Consentimiento local y pin | `pair_prepare` desde socket Unix privado por SSH autorizado; WPF confirmó `Vínculo seguro establecido` |
| Código malformado y reintento | WPF rechazó el código de longitud incorrecta, limpio de la caja al enviar, y aceptó un código renovado válido |
| Persistencia | Reinicio del host conservó el mismo certificado y vínculo; reinicio WPF leyó DPAPI y autenticó antes de indicar disponibilidad |
| Pin incorrecto | Comprobador Windows, usando el código `SecureControl`, rechazó el certificado |
| Token erróneo o ausente | Rechazo desde Windows y prueba nativa Linux |
| Revocación WPF | Host devolvió `revoked`, WPF regresó al inicio vacío y eliminó DPAPI; comprobador Windows probó el token anterior y recibió `unauthorized` |
| Revocación local | Socket Unix privado invalidó el token y canceló el consentimiento |
| Replay y consentimiento reemplazado | Código anterior invalidado por nueva preparación, código utilizado rechazado incluso después de revocar, nueva preparación rechazada mientras existía un vínculo |
| Transporte inseguro | TLS 1.2 y control TCP sin TLS rechazados; no se expone preparación de consentimiento por red |
| Renovación de código e identidad | Se conservó el certificado después de reiniciar el servicio; el código compartido por el usuario se sustituyó por uno nuevo sin mostrarlo en logs |

Las comprobaciones del host pueden repetirse sobre una instancia de prueba aislada y sin vínculo con `python3 tests/integration/t7-security.py <IPv4-del-host> <socket-privado>`. El comprobador Windows se ejecuta desde la raíz, después de vincular WPF a esa instancia, con `dotnet run --project tests/integration/t7-windows/T7.WindowsChecks.csproj -- --wait-revocation`; conserva temporalmente en memoria la credencial de prueba para comprobar que el token es rechazado tras revocar desde WPF. Ambos comprobaron rechazo efectivo sin imprimir credenciales.

Se verificó el estado del host sin vínculo, detención de la unidad, retiro del directorio de ejecución, ausencia de escuchas TCP/UDP 48126/48127, eliminación de la identidad cifrada temporal y ausencia del archivo DPAPI de prueba. El usuario confirmó que retiró las tres reglas UFW, porque `sudo -n` requiere autenticación interactiva. El clon Omarchy permanece limpio en el commit base. H2 sigue en progreso hasta T8 y la revisión independiente obligatoria; video y entradas aún no están integrados y requerirán cifrado y autenticación en H3.
