# H2/T8 — Conexión y reconexión autorizadas

Fecha: 2026-12-20. Base inicial de T8 en ambos equipos: `8ee5b732ae00709eab747ec15b6ce003768ad161`. H1 aprobado; T5–T7 completadas. Estado T8: completada con excepción autorizada del ensayo físico sin WAN, diferido a T20. H2 aprobado en segunda revisión independiente ([informe final](h2-review-final.md)). El objetivo es el control seguro V1 de T7.

## Comportamiento Windows

- Al abrir sin argumentos y encontrar un vínculo DPAPI, intenta autenticar automáticamente. El inicio usa los estados Conectando, Autorizado, No disponible, Error de enlace y Sin dispositivos vinculados del diseño WPF.
- Reutiliza TLS 1.3 con nombre y huella SHA-256 fijados, token de T7 y respuesta authenticated. Una comprobación positiva permite verificar de nuevo en un clic y realiza otra comprobación cinco segundos después mientras se permanece en el inicio.
- Ante fallo de comunicación o identidad en la IP guardada, descubre direcciones LAN. Cada candidato debe superar los mismos controles TLS y autenticación. Solo entonces actualiza la IP en el vínculo DPAPI, conservando huella y token. Plazo de cada autenticación: cinco segundos; búsqueda adicional acotada a diez segundos. Si no se recupera, el inicio permite reconectar manualmente.
- Cancelar y cerrar la ventana interrumpen la operación. El rechazo unauthorized desde la identidad comprobada retira la credencial y solicita una nueva vinculación. La revocación remota también utiliza la reconexión para localizar la identidad vinculada.
- La preferencia de conexión automática persistente corresponde a T18. La apertura de escritorio remoto, video y entradas corresponde a H3. El servidor y los mensajes V1 de T7 se conservan.

## Evidencia disponible

Windows nativo build 26300, SDK 10.0.405 y Desktop Runtime 10.0.16 x64. Árbol inicialmente limpio y HEAD igual a la base. Desde la raíz:

```powershell
$dotnet = Join-Path $env:LOCALAPPDATA 'po-link\tools\dotnet-10.0.405\dotnet.exe'
& $dotnet restore apps/windows-client/PoLink.Windows/PoLink.Windows.csproj
& $dotnet build apps/windows-client/PoLink.Windows/PoLink.Windows.csproj --no-restore
& $dotnet test apps/windows-client/PoLink.Windows/PoLink.Windows.csproj --no-build
& $dotnet build tests/integration/t7-windows/T7.WindowsChecks.csproj
& $dotnet run --project apps/windows-client/PoLink.Windows/PoLink.Windows.csproj --no-build
```

Restore y ambas compilaciones exitosos con cero advertencias/errores. dotnet test devolvió 0 sin proyecto de pruebas unitarias. Apertura WPF del binario final: ventana nativa respondía, cierre normal, código 0. SHA-256 DLL WPF local: `5b2a3565b9b8324e7681dda3beaaa2ac893d9a57b26b3da5e19155323ee717f4`. Esta prueba de arranque no acredita los estados con un host vinculado.

Omarchy por SSH con BatchMode y StrictHostKeyChecking: repositorio limpio en la base, kernel 7.3.6-17-omarchy, Rust/Cargo 1.100.1, Hyprland 0.57.2, panel eDP-1 activo. Ethernet abajo y Wi-Fi 192.168.68.58/22 activo. Desde apps/linux-host:

```bash
cargo fmt --check
cargo build --offline --locked
cargo clippy --offline --locked --all-targets -- -D warnings
cargo test --offline --locked
```

Todos exitosos (4 unitarias + 2 de proceso). SHA-256 binario Linux de la base: `a668a81727805ae38f091ed928fd2f2751a05e72ba6d95ad94dddb8a5d287ab0`. Sin escuchas 48126/48127 al finalizar. No se cambió configuración, firewall, monitores ni credenciales, ni se sincronizaron cambios.

## Matriz de validación conjunta (plan inicial)

Después de commit/push autorizado, sincronizar desde árbol limpio con pull --ff-only autorizado y confirmar el SHA final Windows/Omarchy. Recompilar ambos binarios y registrar versión, SHA-256, medio real y tiempos. Usar instancia transitoria aislada, mismo directorio de estado de prueba cifrado entre cambios de IP, reglas UFW limitadas autorizadas y recuperación documentada conforme a T7.

| Caso | Evidencia requerida |
|---|---|
| Ethernet | Vincular con autorización local y comprobar conexión en WPF; cerrar/abrir cliente e iniciar autenticación automáticamente; medir duración hasta Autorizado (objetivo Ethernet <5 s). |
| Wi-Fi | Cambiar a Wi-Fi con Ethernet desconectado y reiniciar host en la nueva IP con el mismo estado; verificar redescubrimiento, TLS y actualización de IP sin nuevo consentimiento; repetir sentido inverso. |
| Sin WAN | Desconectar físicamente WAN del Deco manteniendo LAN; verificar autenticación, reinicio y reconexión, restaurar WAN tras prueba. |
| Pérdida del host | Detener host, observar No disponible/error y reintentar luego de reiniciar; probar cancelación durante búsqueda y cierre sin falso éxito. |
| Negativas | Pin distinto, token inválido y revocado, control no autorizado y protocolo incompatible; verificar que ningún anuncio sustituye identidad y que revocar retira vínculo. Repetir pruebas T7 pertinentes. |
| Limpieza | Revocar vínculo de prueba, detener unidad, retirar estado temporal y reglas UFW autorizadas, verificar puertos y árbol limpio, conservar configuración previa. |

Con una vinculación de prueba guardada, el comprobador existente admite una IP anterior y la IP esperada actual para probar redescubrimiento sin alterar el almacenamiento:

```powershell
& $dotnet run --project tests/integration/t7-windows/T7.WindowsChecks.csproj -- --reconnect-from 192.168.68.59 192.168.68.58
```

Ejecutar con el host accesible por Wi-Fi y la dirección anterior fuera de servicio; invertir direcciones para Ethernet. Verificar persistencia real de la nueva IP también desde WPF. El comprobador se compiló, pero la prueba requiere la instancia vinculada y queda pendiente.

Al satisfacer esta matriz, actualizar TASKS y preparar revisión independiente obligatoria de H2 desde la base H2 `273b56f1afefb66f417874359b6724fea6d3e45b` hasta objetivo exacto. Detenerse antes de H3.


## Continuación desde Omarchy

Árbol Omarchy limpio en `8ee5b732ae00709eab747ec15b6ce003768ad161`; `git pull --ff-only` autorizado completó fast-forward a `c2a79a6a1fb9245d88467d7b2a5e9bb043973629`, SHA esperado comprobado y árbol limpio tras sincronizar. Windows había documentado la publicación del mismo commit; falta verificarlo directamente en esa PC.

En Omarchy nativo, kernel 7.3.6-17-omarchy, Hyprland 0.57.2, Rust/Cargo 1.100.1, panel eDP-1 activo a 2880×1800, escala 2. La única interfaz LAN con IPv4 activa era Wi-Fi `wlp194s0` con 192.168.68.58/22; ruta por defecto vía 192.168.68.1. Ethernet aún desconectado.

- `cargo fmt --check`, `cargo build --offline --locked`, `cargo clippy --offline --locked --all-targets -- -D warnings`, `cargo test --offline --locked` exitosos, 4 pruebas unitarias y 2 de proceso. SHA-256 binario Linux `a668a81727805ae38f091ed928fd2f2751a05e72ba6d95ad94dddb8a5d287ab0`, Cargo.lock `7e49712f6bbb6a86f63733b67aef1b43d135dcd8bdc343af2c39e4dd3d0827d3`.
- Se ejecutó `python3 tests/integration/t7-security.py 192.168.68.58 <socket privado>` en una unidad systemd de usuario transitoria con estado cifrado temporal, escuchas explícitas en la IP Wi-Fi vigente y `NoNewPrivileges=yes`. Los 21 casos pasaron: tokens ausente, incorrecto y revocado, intento de vinculación sin consentimiento, preparación remota, versión incompatible, pin incorrecto, TLS 1.2, control en claro, consentimiento reemplazado, vinculación, autenticación, replay, revocación remota y local. El reinicio conservó la identidad TLS y el estado sin vínculo. Las pruebas fueron locales al host, no acreditan transporte Windows–Omarchy.
- Unidad detenida, directorio runtime y estado de prueba retirados; `ss -lntu` confirmó ausencia de escuchas 48126/48127. Sin cambios de firewall, monitores ni política energética.

Para continuar con la matriz conjunta se comprobó TCP/22 de Windows 192.168.68.54: conexión sin respuesta (timeout). El acceso SSH de desarrollo documentado es Windows→Omarchy, no hay identidad SSH de Windows fijada en Omarchy. Se solicitó coordinación con la PC Windows y conexión física Ethernet. No se han ejecutado las pruebas Windows conjuntas, cambio de medio ni corte WAN; se requiere intervención para establecer el acceso/coordinación y efectuar los cambios físicos. T8 permanece en progreso y H2 no ha alcanzado la aceptación para solicitar revisión.


## Pruebas conjuntas tras habilitar SSH hacia Windows

Omarchy ya se encontraba en `c2a79a6a1fb9245d88467d7b2a5e9bb043973629`, con las dos ediciones documentales de evidencia local anteriores. Windows: árbol limpio, HEAD y origin/main coincidentes con el mismo SHA. Huella SSH Ed25519 comunicada por el usuario y cotejada mediante `ssh-keyscan` y `ssh-keygen -lf`: `SHA256:vT0JHdC/rZ4p4BUiN+Azhjsoc68QfokSqpTTcOFn8uw`. Se fijó en archivo known_hosts dedicado. Con `BatchMode=yes`, `IdentitiesOnly=yes` y `StrictHostKeyChecking=yes` se verificó acceso por Ethernet y Wi-Fi al usuario Windows `tachii-4gaming`, host DESKTOP-87TUUP2. OpenSSH cliente emitió aviso informativo sobre ausencia de intercambio poscuántico en el servidor Windows; la identidad Ed25519 y autenticación por clave fueron verificadas.

Windows nativo build 26300, SDK 10.0.405 y Desktop Runtime 10.0.16. Restore, build, test WPF (sin proyecto unitario) y build del comprobador ejecutados por SSH sin errores; ambas compilaciones con cero advertencias. SHA-256 de DLL WPF recompilada `4bedc1e462e79de69292c843aaa10cf4afc545e82ee8da9e49168f1ab952a71d`, comprobador `46b340640648a1fdf83105a3c77877fee67c92d2be9067a402ef451560a59e83`. Binario Omarchy y Cargo.lock con los hashes de la sección anterior. La sesión gráfica real de Windows (ID 1) se automatizó con UI Automation mediante una tarea transitoria de usuario, coordinada desde SSH. Se comprobó ausencia de vínculo previo y se utilizó una instancia Linux transitoria con estado cifrado aislado, conservado entre reinicios y cambios de dirección.

| Caso | Resultado observado |
|---|---|
| Ethernet, 192.168.68.59, `enp195s0` a 1000 Mbit/s | Consentimiento por socket privado mediante SSH autorizado, WPF Autorizado por TLS 1.3 y DPAPI guardado. 1.011 ms desde Autorizar vínculo a Autorizado. |
| Autoconexión Ethernet | Tres aperturas nativas, 1.575 / 1.354 / 1.667 ms desde inicio del cierre/apertura hasta Autorizado; todas <5 s. Reconexión manual 696 ms. |
| Pruebas negativas Windows | Comprobador de integración: autenticación DPAPI válida, pin erróneo rechazado, token desconocido rechazado. |
| Pérdida de host | Detención de unidad en Ethernet, WPF No disponible y mensaje Host sin respuesta en LAN; cancelación de reintento regresó a No disponible y conservó vínculo. Cierre WPF código 0. Tras reiniciar host con el mismo estado y abrir cliente, Autorizado en 1.300 ms. |
| Cambio Ethernet → Wi-Fi | Ethernet desconectado mediante NetworkManager y físicamente (confirmación del usuario); ruta exclusivamente `wlp194s0`, 192.168.68.58/22. Host reiniciado en .58, mismo estado cifrado. Comprobador con IP anterior .59 verificó redescubrimiento autenticado, pin y token conservados, sin modificar el vínculo guardado (8.859 ms incluyendo arranque dotnet). WPF reintento mostró Autorizado .58 en 8.524 ms; apertura posterior en 1.206 ms y reconexión manual en 458 ms, confirmando persistencia real de la IP nueva. |

Tiempos de WPF medidos mediante Stopwatch monotónico del automatizador interactivo y espera del elemento Autorizado junto a IP esperada. La primera automatización requirió corregir la codificación Unicode del script PowerShell y selección de controles de edición; los resultados positivos corresponden a las pruebas repetidas con esos ajustes, sin cambiar los binarios del proyecto. La prueba de pérdida valida el canal de control V1; no hubo transmisión de video.


### Retorno a Ethernet, identidad alternativa y revocación

- Durante un intento de prueba sin WAN, el usuario desconectó Wi-Fi durante 45 s y lo restableció. El verificador registró accesibilidad a Internet antes de perder SSH; no acreditó una LAN operativa sin WAN. Al regresar, WPF mostraba No disponible; reconexión manual por Wi-Fi a .58 en 417 ms, con vínculo intacto. Esto acredita recuperación del corte de enlace Wi-Fi.
- Usuario reconectó Ethernet; NetworkManager reactivó `enp195s0`, dirección .59/22, enlace 1000 Mbit/s, ruta preferente a Windows con origen .59. El servicio se detuvo en .58 y reinició en .59 con el mismo directorio de estado cifrado. El comprobador `--reconnect-from 192.168.68.58 192.168.68.59` pasó con pin/token conservados y almacenamiento sin cambios (5.927 ms incluyendo arranque dotnet). WPF, desde No disponible, reintentó en 5.524 ms y quedó Autorizado .59; tras cerrar/abrir autenticó en 1.235 ms.
- Se detuvo el host auténtico y se inició otra instancia con estado aislado y certificado distinto en .59. WPF no llegó a Autorizado durante 25 s de observación, mostró Error de enlace e Identidad TLS incompatible, conservó DPAPI y el host alternativo permaneció sin vínculo. Fingerprint SHA-256 alternativo `0038B6DB7D174290CB7BB32B7BD72A93E0552CCD400B0B9F67D2B319AD5B23C7`; original `F9F92465DFC20168D5F1EDCB7FCC88CA6FB2664A611CC5EF820D925F7CA9E5E0`. Al restaurar la instancia auténtica, WPF reconectó en 396 ms.
- El comprobador Windows `--wait-revocation` autenticó, rechazó pin y token incorrectos; WPF ejecutó Configuración → Revocar vínculo → Confirmar revocación, regresó a No hay dispositivos vinculados con mensaje Vínculo revocado, y el comprobador rechazó el token anterior por TLS y confirmó eliminación DPAPI. `pair_status` local confirmó `linked=false`.
- Cierre limpio WPF, eliminación de tarea programada y directorio temporal de UI Automation, DPAPI de prueba ausente; Windows limpio en `c2a79a6a1fb9245d88467d7b2a5e9bb043973629`. Unidad Linux detenida, directorio runtime y los dos directorios de estado cifrado temporal retirados, puertos TCP/UDP 48126/48127 libres, ambas interfaces activas según su estado anterior. El usuario confirmó el retiro de reglas UFW temporales. SSH de desarrollo Windows conservado: servicio sshd Running, StartMode Auto, escucha exclusiva 192.168.68.54:22 y acceso por identidad fijada.

### Decisión de aceptación y revisión

El usuario autorizó explícitamente el 2026-12-20 cerrar T8 con la excepción de la prueba física sin WAN y trasladar esa validación a T20, por no disponer en este momento de acceso al enlace WAN del Deco. El criterio SPEC se conserva y deberá ser probado físicamente en T20 con la LAN operativa y WAN desconectada; el corte Wi-Fi anterior no acredita ese escenario.

T8 completada con la excepción registrada, H2 pendiente de revisión independiente desde base `273b56f1afefb66f417874359b6724fea6d3e45b`. Alcance técnico hasta `c2a79a6a1fb9245d88467d7b2a5e9bb043973629` más evidencia documental de la continuación desde Omarchy. La revisión debe considerar la excepción autorizada, autenticación de control, identidad, ciclo de vida del vínculo, reconexión y superficie de red, además de los focos ya especificados en TASKS. H3 permanece pendiente hasta el dictamen de revisión.

## Correcciones tras revisión independiente de H2

Informe [H2](h2-review.md), veredicto CHANGES_REQUIRED sobre `b3ecd31955a257fdfdad04cfd981d2625b33aca1`. Ambos hallazgos se reprodujeron antes de modificar código, con los archivos C# originales compilados en Windows y el host Rust nativo real, instancia aislada Ethernet .59. Dos procesos Windows distintos cargaron estado sin vínculo; el primero se vinculó y el segundo recibió `already_linked` y eliminó el DPAPI compartido. El token original seguía autenticando en memoria, mientras un cliente nuevo quedaba sin vínculo. Para P2 se dejó UDP bloqueado, con DPAPI apuntando a .58; la reconexión quedó No disponible, la navegación a vinculación manual estaba deshabilitada y la autenticación TLS directa a .59 funcionó. P1 alto, P2 medio y obligatorio por la alternativa de IP manual de SPEC. El usuario autorizó corregir ambos.

- **P1.** El cliente real adquiere un `FileStream` con `FileShare.None` sobre el archivo de sincronización `link.v1.lock`, en el mismo directorio por usuario que el DPAPI, antes de cargar credenciales. El handle se conserva hasta la salida del proceso; el archivo vacío puede permanecer y la exclusión se libera incluso al terminar el proceso abruptamente. Una apertura concurrente muestra un mensaje y sale con código 3 antes de crear el modelo de vista; el modo de previsualización explícito no usa el vínculo. Se conserva el guardado previo al envío de la vinculación para recuperación ante pérdida de respuesta.
- **P2.** En No disponible o Error de enlace con vínculo, Inicio muestra la entrada IP de reconexión y acción de conexión manual. Se valida IPv4 privada en LAN y se autentica directamente sobre la dirección indicada con el pin y token existentes; solo una autenticación exitosa actualiza DPAPI. IP inválida, identidad distinta, cancelación o error de transporte preservan el vínculo anterior. El rechazo de un token por la identidad TLS verificada conserva la semántica anterior de revocación. La búsqueda automática y reconexión habitual permanecen disponibles. El protocolo y servidor Linux no cambiaron.

### Validaciones de regresión

Windows build 26300, SDK .NET 10.0.405, Desktop Runtime 10.0.16 x64; ambos clones sincronizados y confirmados en `b3ecd31955a257fdfdad04cfd981d2625b33aca1` antes del ensayo. Se compiló de forma nativa una copia temporal de las fuentes de ese commit con las correcciones, cotejadas por SHA-256 con el working tree de Omarchy. SHA-256 DLL WPF `82857d79aa69a189fbc0df6774ec9fd77f1e9ce390d5135cb5dcae8a06e2d483`; comprobador final `2b3f31de4f0aed118f0b0c1dabc361fc4344e3389fe218f8be70ad388a7472e9`. `dotnet restore`, `dotnet build --no-restore`, `dotnet test --no-build` (sin proyecto unitario WPF) y build de `tests/integration/t7-windows/T7.WindowsChecks.csproj` correctos; ambas compilaciones sin advertencias ni errores. Omarchy Hyprland 0.57.2, Rust/Cargo 1.100.1; binario host sin modificaciones SHA-256 `a668a81727805ae38f091ed928fd2f2751a05e72ba6d95ad94dddb8a5d287ab0`. Build/fmt/Clippy y seis pruebas Rust nativas pasaron.

| Prueba | Resultado |
|---|---|
| Exclusión mediante lock | Dos procesos del comprobador, segundo rechazado con código 3; adquisición posterior a cierre normal y a terminación forzada, exitosa. |
| Recuperación de respuesta de vinculación perdida | Se guardó candidato, se envió solicitud TLS real y se cerró el transporte sin leer la respuesta. Modelo de vista nuevo recuperó con autenticación automática y candidato intacto. |
| Reconexión manual con UDP bloqueado | IP previa .58, host .59. Fallo automático confirmado, IP pública rechazada sin alterar DPAPI, cancelación conservó vínculo, pin incorrecto conservó vínculo, token no autorizado rechazado y retirado; IP correcta autenticó conservando pin/token y persistió tras reinicio. |
| WPF real, sesión gráfica 1 | Apertura con IP antigua mostró controles manuales; segundo cliente operativo rechazado antes de abrir ventana principal y terminó con código 3; vista previa disponible en paralelo. Conexión manual a .59 en 488 ms hasta Autorizado, cierre y apertura automática 1.312 ms, revocación retiró DPAPI. Los tiempos fueron medidos por UI Automation con Stopwatch. El primer intento de automatización gráfica verificó los controles y la exclusión, pero falló al comprobar la vista previa por el argumento del automatizador; se corrigió el script y se repitió toda la prueba satisfactoriamente, sin cambiar el binario WPF. |

Comprobador reproducible desde `tests/integration/t7-windows`, con el SDK autorizado:

- `dotnet run --project T7.WindowsChecks.csproj -- --hold-instance-lock`: primer proceso mantiene lock hasta recibir Enter, segundo debe salir con código 3.
- `dotnet run --project T7.WindowsChecks.csproj -- --review-recover 192.168.68.59`: requiere host aislado recién preparado y DPAPI ausente; suministrar JSON de consentimiento local por stdin, sin mostrarlo. Deja vínculo de prueba autenticado para la siguiente comprobación.
- `dotnet run --project T7.WindowsChecks.csproj -- --review-manual 192.168.68.59 192.168.68.58`: requiere vínculo de prueba anterior, cliente cerrado y descubrimiento UDP bloqueado; comprueba todos los casos del modelo de vista. `--review-prepare-ui 192.168.68.58` prepara únicamente el vínculo de prueba para repetir la verificación visual WPF descrita.
- Revocar al finalizar; las pruebas que modifican DPAPI se reservan a una cuenta sin vínculo previo y una instancia aislada.

Se verificó host sin vínculo, eliminación de DPAPI, tarea programada temporal Windows y copia temporal, detención del host y retiro de runtime/estado cifrado aislados. Sin escuchas 48126/48127; clon Windows limpio en el SHA base de correcciones. El archivo de sincronización vacío del cliente puede quedar en su perfil por diseño. La excepción física sin WAN sigue autorizada y diferida a T20.

H2 pendiente de nueva revisión independiente enfocada en P1/P2 y regresiones sobre el working tree de correcciones. H3 permanece pendiente.

### Cierre de revisión

Segunda revisión independiente APPROVED del 2026-12-20, objetivo exacto `d693793ed08cad04bca473453c7900e37b373e5d`. El [informe final](h2-review-final.md) confirma P1 y P2 resueltos, sin nuevos hallazgos relevantes y con la excepción sin WAN diferida a T20. H2 completado; H3/T9 queda pendiente de autorización e inicio.
