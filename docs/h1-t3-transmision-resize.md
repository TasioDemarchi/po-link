# H1 · T3 — Transmisión y resize en vivo

Fecha: 2026-12-19. Evaluación inicial en Windows. Base H1 `edce110aade5c2bd731f2c561939f024f7bb7aaf`; HEAD al iniciar T3 `113391c04e580467cab6f6233d61ac107ccae0fb`. Árbol limpio al inicio, rama `main` coincidente con `origin/main`, que contiene T1 y T2. Tras autorización, `git pull --ff-only` respondió `Already up to date` y confirmó la misma referencia.

## Inventario Windows

| Componente | Evidencia local |
|---|---|
| Windows | 26H2, build 26300.10251, x64 |
| CPU | AMD Ryzen 7 7800X3D |
| GPU dedicada | NVIDIA GeForce RTX 5070 Ti, driver 32.0.16.2147 |
| GPU integrada | AMD Radeon(TM) Graphics, driver 31.0.22044.1 |
| SSH | OpenSSH_for_Windows_9.5p2, LibreSSL 3.8.2 |
| .NET | `dotnet --info` falla: comando no disponible |
| Pantalla | 3440×1440 a 165 Hz, escala 100 % (96 DPI); área de trabajo 3392×1440 (`System.Windows.Forms.Screen` y estadísticas Gliff) |

Inventario mediante `[System.Environment]::OSVersion.VersionString`, registro `HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion`, `HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0` y `HKLM:\SYSTEM\CurrentControlSet\Control\Video\*\0000`, `ssh -V` y `dotnet --info`. CIM no disponible en esta sesión. Moonlight y gliff-win no detectados en PATH; su presencia en otras rutas no está confirmada. Para Linux se conserva el inventario de [T1](h1-t1-monitor-virtual.md), pendiente de verificar versiones de los motores.

## Evaluación documental de motores

| Candidato y versión propuesta para prueba | Capacidad documentada | Incertidumbre para po-link |
|---|---|---|
| Sunshine v2026.914.233613 + Moonlight PC v6.2.0, GPL-3.0 | Captura Wayland `wlr` de salida virtual y decodificación hardware en Windows; H.264/HEVC/AV1 y 4:4:4 según soporte | Resize dinámico no demostrado. El código de negociación de Moonlight deshabilita normalmente DRC; hay reportes de selección incorrecta de salida headless. Confirmar cifrado de video y control. |
| Omarchy-Stream, commit publicado `7bc6d2789b` | Automatización de Sunshine/Moonlight, crea y configura una salida para las dimensiones iniciales al conectar | El cambio es por conexión. Usaría IPC anterior al validado en Hyprland 0.57.2. El instalador incluye cambios de permisos, firewall y servicio. No se encontró licencia del código en el árbol publicado. |
| Gliff server v0.5.1 + gliff-win v0.6.0, MIT | Salida headless de la sesión existente, resize según tamaño en píxeles físicos de la ventana, H.264 y 4:4:4 opcional, decodificación Media Foundation/D3D11, SSH | Cliente Windows independiente y joven; comprobar AMD Vulkan Video, GPU decode, limitación de dimensiones por escala, entradas, recuperación y bloqueo. Transporte SSH requiere identidad del host y una clave previamente autorizada. |

Fuentes consultadas el 2026-12-19:

- [Sunshine release](https://github.com/SunshineStream/Sunshine/releases/tag/v2026.914.233613), [configuración de captura](https://github.com/SunshineStream/Sunshine/blob/master/docs/configuration.md), [licencia](https://github.com/LizardByte/Sunshine/blob/master/LICENSE).
- [Moonlight PC release](https://github.com/moonlight-stream/moonlight-qt/releases/tag/v6.2.0), [repositorio y licencia](https://github.com/moonlight-stream/moonlight-qt), [negociación SDP y DRC](https://github.com/moonlight-stream/moonlight-common-c/blob/master/src/SdpGenerator.c), [incidencia de salida headless en Sunshine](https://github.com/LizardByte/Sunshine/issues/5087).
- [Omarchy-Stream](https://git.i0t.app/i0t/Omarchy-Stream), descripción de los hooks de inicio/fin, dependencias y permisos.
- [Gliff](https://github.com/omacom/gliff), [arquitectura](https://github.com/omacom/gliff/blob/main/docs/architecture.md), [release servidor](https://github.com/omacom/gliff/releases/tag/v0.5.1).
- [gliff-win](https://github.com/wynandt/gliff-win), [release Windows](https://github.com/wynandt/gliff-win/releases/tag/v0.6.0), [configuración y decodificador](https://github.com/wynandt/gliff-win/blob/main/docs/settings.md).

La licencia principal de Sunshine/Moonlight requiere evaluar las condiciones de distribución si se selecciona una integración. Para Gliff, MIT facilita evaluar modificaciones, pero siguen pendientes las licencias de sus dependencias y las condiciones de distribución de H.264/OpenH264. No se ha aprobado ninguna dependencia para el producto.

## Prueba propuesta con ambos equipos

Priorizar Gliff por el soporte declarado de resize en vivo y mantener Sunshine/Moonlight como comparación. Instalar o descargar únicamente tras autorización y confirmar versiones reales. Omarchy-Stream se evalúa documentalmente hasta resolver su licencia y adaptar los procedimientos de recuperación al IPC de T1/T2.

1. En Omarchy, con tapa abierta, comprobar `hyprctl version`, `hyprctl -j monitors all`, `gliff-server --version`, `gliff-probe all` si están disponibles, así como modo y drivers de T1. Verificar una sesión gráfica operativa, el panel físico activo y un acceso local de recuperación.
2. Para Gliff, usar una identidad SSH conocida y verificada. Comprobar acceso previamente autorizado con `ssh -o BatchMode=yes -o StrictHostKeyChecking=yes <usuario@host> true`. Si falta identidad o clave, resolver con el usuario antes de iniciar la prueba. Verificar la huella SHA-256 del ZIP portable v0.6.0 contra `SHA256SUMS` de su release. Mantener binarios, historial, logs y estadísticas fuera del repositorio.
3. Abrir un único cliente, con portapapeles deshabilitado, atajo local Alt+Tab y bloqueo de Windows intacto. Ejemplo propuesto (todavía sin ejecutar):

   ```powershell
   .\gliff-windows.exe --headless --no-clipboard --grab-follows focus --super-l chord --local-chords 'alt+tab,alt+shift+tab,win+shift+s' --stats-out '<ruta-local>\stats.json' --log-dir '<ruta-local>\logs' --config-dir '<ruta-local>\config' '<usuario@host>'
   ```

   Confirmar el formato de los atajos con `--print-settings` antes de conectar. Activar Sharp colour para una segunda serie de pruebas si la ruta de GPU funciona.
4. Para Sunshine, usar captura `wlr`, seleccionar y confirmar la salida de prueba por logs, configurar acceso exclusivamente LAN con vinculación y cifrado obligatorio. Mantener el panel físico activo. Emparejar Moonlight portable v6.2.0 y probar ventana con resolución de transmisión inicial conocida; comprobar si un resize del cliente cambia la salida y el tamaño codificado. Repetir con un cambio explícito del modo del host durante la conexión para distinguir el cambio del compositor del cambio del stream. Aplicar los procedimientos de creación/limpieza y recuperación ya validados en T1; no ejecutar el instalador de Omarchy-Stream. Si el encoder permanece a resolución fija o solo cambia al reconectar, registrar el fallo de resize en vivo.
5. Durante cada serie registrar al menos tres geometrías (16:9, ultrawide y vertical que quepa en la pantalla), y regresar a la inicial. Comparar los píxeles del área de video Windows, el modo de la misma salida headless según `hyprctl -j monitors all` y las dimensiones del stream según el cliente. Registrar la adaptación, si hay reconexión, escala, alineación, FPS/encoder/decoder disponibles y errores. Usar texto pequeño de prueba y coordenadas conocidas cerca de esquinas/centro, teclas y botones con alternancia de foco; no guardar imágenes ni contenido real de aplicaciones.
6. Cerrar el cliente, comprobar que el panel físico sigue activo y recuperar la salida temporal y cualquier entrada de estado Omarchy según T1/T2. Si una salida persiste, recuperar primero el panel y cualquier workspace antes de eliminarla. Verificar que los workspaces originales y su configuración se conservan.

## Pruebas ejecutadas

Evaluación documental e inventario parcial Windows realizados. Con autorización se descargaron y extrajeron ambos clientes portables fuera del repositorio, desde sus releases oficiales. Se verificaron los siguientes SHA-256 contra los digest de los assets publicados:

| Archivo | SHA-256 |
|---|---|
| `gliff-win-v0.6.0-x86_64-pc-windows-msvc.zip` | `6dd052ef592d1e818c3718c711c053d7a30c1179ac4665f65631e9db4d11bf79` |
| `MoonlightPortable-x64-6.2.0.zip` | `6f91d268b41ed5ca8066d9d7578dc403b8db190991ff48f00b1700465f8f7ebf` |

El hash de Gliff también coincide con `SHA256SUMS`. `Get-AuthenticodeSignature` devolvió `Valid` para `gliff-windows.exe`, `gwin-verify.exe` (Wynand Theunissen) y `Moonlight.exe` (Cameron Gutman). `Moonlight.exe --version` devolvió `Moonlight 6.2.0`. La prueba `gliff-windows.exe --print-settings` finalizó con código 0 y confirmó pantalla propia, portapapeles desactivado, foco de ventana, Alt+Tab y Alt+Shift+Tab locales configurados y uso del acorde alternativo para Super+L. El comportamiento efectivo de entradas todavía requiere conexión.

La notebook respondió a ICMP desde la interfaz Ethernet de Windows (una muestra RTT de 7 ms, sin valor de latencia de interacción). Los primeros intentos de TCP/22 y puertos TCP/47984 y TCP/47989 de Sunshine no respondieron. Se generó una clave Ed25519 dedicada y el usuario autorizó su parte pública en Omarchy. Posteriormente se verificó la huella Ed25519 del servidor contra la entregada por el usuario y se autenticó por SSH con comprobación estricta del host, sin contraseña. El `ssh-keyscan` incluido en Windows 9.5 no negoció el KEX con el servidor 10.6; se usó el OpenSSH 10.6p2 instalado con Git para verificar y conectar. También se comprobó SSH nativo de Windows con `curve25519-sha256`. El alias local `po-link-h1-omarchy` permite al cliente usar la clave y la identidad de host de prueba.

### Omarchy nativo

Se confirmó Hyprland 0.57.2, kernel 7.3.6-17-omarchy, Gliff 0.5.1-1, Mesa y vulkan-radeon 26.3.1. `gliff-server --version` devolvió 0.5.1. `sunshine` no estaba instalado. El repositorio Linux reportó HEAD `113391c04e580467cab6f6233d61ac107ccae0fb` con árbol limpio.

Ejecutados `gliff-probe protocols`, `gliff-probe gpu` y `gliff-probe roundtrip` sobre la sesión gráfica existente. Los protocolos de captura, entrada virtual y DMA-BUF pasaron. El GPU AMD Radeon 840M (RADV GFX1153) anunció H.264 VA-API encode/decode y Vulkan Video encode con máximo 4096×4096. El proceso de prueba de Gliff seleccionó `encode=Gpu decode=Gpu dual=true`, decodificó 10/10 frames sintéticos a 88,7 FPS, mínimo PSNR RGB 50,7 dB. Estos resultados son del roundtrip local sintético del proveedor y no miden rendimiento extremo a extremo por LAN.

Antes de conectar, se verificó que el panel eDP-1 fuera la única salida activa, modo 2880×1800@60.001, escala 2, y tres workspaces ocupados 1–3 con cuatro ventanas en total. Se guardaron hashes y estado de línea base en un snapshot local privado del host.

### Resize en sesión activa Windows–Omarchy

Cliente gliff-win 0.6.0 portable y servidor Gliff 0.5.1 ejecutándose con host key verificada, captura headless, portapapeles apagado y sin deshabilitar el panel físico. La ventana se abrió en Windows mediante el cliente real, no un simulador. Se usó `SetWindowPos` de Win32 para cambiar la geometría de ventana y `hyprctl -j monitors all` para verificar salida y dimensiones antes/después. El tamaño del área de video y el stream provienen del JSON de estadísticas del cliente. Las medidas temporales provienen de `sent_ms`, `applied_ms` y `first_picture_ms` del cliente.

| Geometría exterior Windows | Área de video Windows | Modo Hyprland y stream | Desde envío hasta modo aplicado | Hasta primera imagen |
|---|---|---|---:|---:|
| 1600×1000 | 1584×929 | 1584×928 | 136 ms | 166 ms |
| 3000×1100 | 2984×1029 | 2984×1028 | 127 ms | 162 ms |
| 900×1300 | 884×1229 | 884×1228 | 132 ms | 159 ms |
| 1600×1000 | 1584×929 | 1584×928 | 119 ms | 140 ms |

Todas las etapas conservaron la misma salida `gliff-1` ID 1, backend headless, escala 1 y 60 Hz. El panel eDP-1 mantuvo su modo, escala y DPMS activos. El stream quedó un píxel por debajo del área de video en altura por alineación par, con dimensiones idénticas al modo del compositor. Se registraron 0 reconexiones y 0 errores de decodificación. Gliff reportó `GPU→GPU`; el log confirmó encode GPU H.264 Single420 y decodificación Media Foundation D3D11 sobre RTX 5070 Ti. Los tiempos hasta primera imagen miden el resize después del envío, no el gesto completo de arrastre ni la latencia de interacción.

En una muestra posterior, durante actividad de escritorio de prueba, 188 frames y 188 ACK, sin errores de decode/drain, p50 de decodificación 1,0 ms y p95 1,8 ms. La tasa máxima solicitada fue 60 FPS; estos contadores no demuestran 60 FPS sostenidos bajo carga. El log también mostró una resolución de video de 3440×1440 al maximizar durante la prueba manual; no se consultó el modo Hyprland simultáneamente para esa etapa.

### Texto e interacción

Se abrió una terminal `foot` aislada en el workspace 21 de `gliff-1` con texto de prueba ASCII y muestras rojo, verde y azul. El usuario confirmó que mouse y teclado reaccionaban bien y Alt+Tab permanecía en Windows. La entrada `po-link T3` llegó a la terminal abierta por el usuario; la terminal sintética registró un clic de botón izquierdo (columna 91, fila 21). Las estadísticas de Gliff registraron siete pulsaciones del botón izquierdo en la prueba, y al consultar posteriormente quedaron cero teclas y cero botones retenidos. La prueba no incluyó barrido exhaustivo de coordenadas ni todos los atajos de foco.

El usuario observó texto de color extraño, especialmente rojo, con Single420. Se activó `Sharp colour` en el cliente y se reconectó deliberadamente después de cerrar las terminales de prueba. El log confirmó `Dual420` (reconstrucción 4:4:4) a 1584×928, encoder GPU y decoder GPU D3D11, cap 60 FPS. Se abrió la misma muestra de texto de nuevo. El usuario confirmó que ahora se veía bien. Se conservó esta configuración como preferencia para las pruebas posteriores. No se guardaron capturas en Git.

### Cierre y recuperación

La terminal auxiliar del usuario se cerró, la terminal de prueba se detuvo mediante su unidad transitoria de usuario y Gliff terminó voluntariamente. El cliente reportó `Complete=true`, `End=bye`, `SshExit=0`, 3056 frames/3056 ACK acumulados sin fallos de decode, p50 1,1 ms y p95 2,9 ms. Estos contadores incluyen actividad variable y el cambio de sesión; no se usan para aceptar los objetivos de rendimiento de T4.

El cierre eliminó `gliff-1`, dejó el panel eDP-1 en el modo y DPMS originales y los tres workspaces ocupados con el conteo de ventanas inicial. Omarchy había persistido una entrada `gliff-1` en `workspaces`. Se eliminó únicamente esa entrada después de demostrar que el contenido candidato coincidía byte a byte con el original, y se recargó `config-only`. La verificación final confirmó los cinco hashes originales, monitores/workspaces iguales a la línea base, `hyprctl configerrors` vacío y ningún `gliff-server` activo (`T3_RECOVERY_OK`). La prueba de cierre voluntario se completó con panel físico siempre activo; los escenarios disruptivos de red y procesos quedan en sus tareas correspondientes.

## Decisión T3

Seleccionar Gliff server 0.5.1 y gliff-win 0.6.0 para la prueba de rendimiento T4, con `Sharp colour` habilitado, encode/decode por GPU, resolución de ventana dinámica y SSH autenticado con identidad del host verificada. Es el candidato que demostró las dimensiones reales durante una misma sesión, reacción de entradas y texto de color legible con el perfil 4:4:4 en ambos equipos. Sunshine/Moonlight y Omarchy-Stream se mantienen como alternativas documentadas; no se ejecutó Sunshine en Omarchy y la automatización de Omarchy-Stream se descartó para esta prueba por adaptar la resolución al conectar, requerir cambios de permisos y carecer de licencia de código identificada.

Queda pendiente en T4 medir rendimiento en movimiento, latencia de interacción, conexión, resize desde el gesto completo e impacto sobre el juego; revisar dependencias y términos de distribución de H.264, y confirmar la decisión arquitectónica final de H1. También quedan para los hitos correspondientes la integración del flujo de vinculación/revocación, la política de bloqueo y foco, y la automatización segura del traslado/restauración de workspaces y limpieza del estado de Omarchy. El alias y la clave SSH de prueba quedan en Windows para volver a conectar en T4; la sesión está cerrada.

### Estado de aceptación

T3 completada con resize real, GPU encode/decode, nitidez confirmada por el usuario con Sharp colour, entradas manuales, cierre voluntario y restauración comprobados, evaluación de candidatos/licencias y motor seleccionado para T4. El usuario pidió terminar la sesión de trabajo en este punto; T4 sigue pendiente y H1 requiere revisión independiente antes de H2.
