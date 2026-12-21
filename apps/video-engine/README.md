# Motor de video de po-link (T9)

Versiones fijadas por H1:

- Linux: [Gliff v0.5.1](https://github.com/omacom/gliff/tree/fc8cb3bf7e940ac8820ca16efb3735c150283061), commit `fc8cb3bf7e940ac8820ca16efb3735c150283061`. Cargo.lock SHA-256 `0472d62feeefd5e2ca7c06be79a27da9b162347ae42a14dd12bd5baa61abcb83`.
- Windows: [Gliff Windows zero-copy](https://github.com/wynandt/gliff-win/tree/46fed40bce8c18294b7330fc767c084b2d0d33cb), commit `46fed40bce8c18294b7330fc767c084b2d0d33cb`, árbol `fc0d71dcdfd3fe769e78f35dcc3284d16d0a94a1`, Cargo.lock LF SHA-256 `4918c98c15807d340c02c645c0604ecc07c5193f7a782d58ac6497aababfc7e8`. El checkout Windows con CRLF tiene hash `6b0272cbde6658b989bbe9c7700b503fc530079ecd50f3913ddf95b96f159f70`.

## Construcción privada

En clones externos de las fuentes, comprobar `git rev-parse HEAD` y aplicar el parche Linux desde este repositorio con `git apply --check /ruta/po-link/apps/video-engine/patches/gliff-v0.5.1-pacing.patch` y luego `git apply /ruta/po-link/apps/video-engine/patches/gliff-v0.5.1-pacing.patch`. Ejecutar con Rust/Cargo 1.100.1 `cargo build --locked --release -p gliff-server` y `cargo test --locked --release -p gliff-server`. El parche de integración tiene contexto normal. Las líneas de contexto vacías conservan su prefijo de espacio del formato unified diff, por lo que `git diff --check` sobre el archivo de parche puede señalar esos espacios; se conserva el hash del parche validado. Los parches históricos de diagnóstico de H1 requieren `git apply --unidiff-zero` y se conservan en `docs/experiments`.

El parche de integración fija el piso de bytes en vuelo a cuatro cuadros, pacing por fase a 60 Hz, cap de sesión de 30/60 y modo `--video-only` que exige VA-API y Dual420 y conserva geometría base. El cap se lee por argumentos una vez. La ruta experimental Vulkan Video y la instrumentación histórica quedan excluidas del parche.

En Windows, obtener el commit exacto mediante `git fetch origin 46fed40bce8c18294b7330fc767c084b2d0d33cb` y checkout detached. Usar Rust 1.99.1 (rust-toolchain.toml), NASM 3.02 verificado por el SHA-256 fijado en `scripts/install-nasm-windows.ps1` de upstream y MSVC/Windows SDK. Desde el clon Windows ejecutar `cargo +1.99.1 build --release --locked -p gliff-windows` y `cargo +1.99.1 test --locked -p gliff-windows`. Inventario Windows: `cargo tree --locked --target x86_64-pc-windows-msvc -p gliff-windows -e normal,build --prefix none --format '{p} | {l}'` y deduplicar, quitando la ruta local del paquete raíz. Ver [inventario de Windows](inventory/gliff-windows-msvc.txt) y [Linux H1](../../docs/h1-t4-gliff-server-dependencies.txt). Conservar LICENSE, NOTICE y avisos de ambos upstream y dependencias en T19. La distribución H.264 permanece pendiente según H1.

## Ejecución T9

Configurar `PO_LINK_VIDEO_ENGINE` con la ruta absoluta al servidor Linux compilado. El host se ejecuta con los parámetros H2 `--socket`, `--lan` y `--state-dir`. El cliente WPF usa `PO_LINK_VIDEO_CLIENT` (ejecutable Gliff Windows absoluto) y `PO_LINK_VIDEO_BRIDGE` (ejecutable PoLink.VideoBridge absoluto, compilado con .NET SDK 10.0.405). Con un vínculo autorizado, el inicio ofrece Video 30 FPS y Video 60 FPS, que abren una ventana nativa del motor. El proceso puente carga la credencial DPAPI, verifica el certificado fijado y solicita video sobre TLS H2. El motor usa una carpeta de configuración temporal por sesión con Sharp colour y GPU decode; los contadores de Gliff quedan en `stats.json` dentro de esa carpeta. La interfaz gráfica final, integración de entradas y resize se validarán en T10–T12 y la distribución en T19.

## Ampliación T10

Aplicar [parche de entradas](patches/gliff-v0.5.1-interactive.patch) después del parche T9 (mismo commit upstream). `--interactive` habilita los dispositivos de entrada en la salida headless, mantiene el perfil estricto de video y conserva el portapapeles desactivado. El cliente WPF inicia escritorio interactivo por TLS con el tipo `interactive_open`. La conexión `video_open` sigue siendo de solo video. Aplicar también [parche de cursor Windows](patches/gliff-win-v0.6.0-composited-cursor.patch) al commit Windows fijado mediante `git apply --check` y `git apply`; construir y probar con los mismos comandos Cargo. La sesión interactiva solicita `paint_cursors` en la captura Wayland y no inicia la captura separada de forma del cursor. El renderer lee `PO_LINK_SESSION_MODE` al iniciar, y usa `SetCursor(NULL)` dentro de la imagen y con foco en modo `interactive`. Al salir de la vista o perder foco se restablece el cursor nativo. Se utilizan [la opción del protocolo Wayland](https://wayland.app/protocols/ext-image-copy-capture-v1) y [las API Win32 de cursor](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setcursor).

## Ampliación T11

Después de los parches anteriores, aplicar [resize Linux](patches/gliff-v0.5.1-resize.patch) y [resize Windows](patches/gliff-win-v0.6.0-resize.patch) en sus respectivas fuentes, con `git apply --check` seguido de `git apply`. Se conserva el mecanismo de resize de Gliff (fin del gesto o 200 ms de estabilización) y la geometría/cap de la sesión. Linux exige confirmar el modo de Hyprland antes de actualizar la geometría, y comprueba la restauración cuando el encoder rechaza un tamaño. Windows conserva el muestreo entero cuando la conversión de DPI introduce un error de redondeo en los píxeles físicos. Los límites existentes de Gliff son 4096 por lado y 3840×2160 píxeles totales, limitados adicionalmente por el encoder y por las capacidades declaradas en Hello. Se ajusta a dimensiones pares y al numerador de la escala cuando Hyprland requiere tamaño lógico entero.

## Ampliación T12 (foco y overlay)

En el árbol Windows ya parcheado hasta T11, aplicar [foco](patches/gliff-win-v0.6.0-focus.patch) y [overlay](patches/gliff-win-v0.6.0-overlay.patch) mediante `git apply --check` y `git apply`. La sesión po-link usa el modo `--grab-follows focus` y mantiene los acordes locales `alt+tab,alt+shift+tab,win+shift+s`. El hook verifica el foco real de Win32 antes de enviar cada tecla; el mouse también verifica el foco, los límites de la imagen y la captura de botones. La pérdida de foco ordena `ReleaseInput` en el canal de la sesión y libera la captura local. Las entradas de limpieza (Up/stop) siguen enviándose al perder el foco.

El botón de estadísticas de la barra del renderizador alterna Oculto → Básico (RTT y FPS de presentación) → Detallado (además bitrate de video, tiempo medio de decodificación cuando se dispone de él, dimensiones, cap y backend) → Oculto. Se inicia oculto. El RTT mide el ida y vuelta Ping/Pong del protocolo existente sobre la sesión TLS, usando el reloj monotónico local y descartando respuestas vencidas; incluye colas del canal. No hay un contador de pérdida de paquetes válido para el overlay TCP/TLS, por lo que ese dato se omite. El JSON de estadísticas conserva los contadores previos y agrega `overlay`, `presented_fps` y `rtt_ms`. La persistencia de preferencias corresponde a T18. El overlay se dibuja en la esquina inferior derecha. Véase [evidencia y pruebas nativas](../../docs/h3-t12-foco-overlay.md).

## Correcciones de revisión H3

Después de los parches T12 Windows, aplicar [correcciones H3](patches/gliff-win-v0.6.0-h3-review.patch) mediante `git apply --check` y `git apply`. El lanzador po-link fija `--super-l chord` (Win+L sigue siendo local y el acorde Ctrl+Alt+L envía Super+L remoto) y `--sharp-colour`; los controles correspondientes quedan deshabilitados, incluso si la configuración guardada contiene elecciones incompatibles. El servidor interactivo sigue exigiendo Dual420. La carpeta de configuración y estadísticas de cada proceso se elimina al terminar o al fallar el inicio. Los comprobadores de integración fijan `PO_LINK_VIDEO_STATS_DIR` a su directorio de evidencia existente para conservar las estadísticas finales fuera de la carpeta que se elimina.

## Ampliación T13 (continuidad de workspaces)

En Linux, después de los parches T9/T10/T11, aplicar [workspaces](patches/gliff-v0.5.1-workspaces.patch) con `git apply --check` y `git apply`. Reconstruir el servidor y `po-link-host`. El host pasa `--continuity` exclusivamente al abrir una sesión `interactive_open` autenticada y entrega el helper Python incorporado al binario. Se requiere Python 3, el IPC Hyprland 0.57 y el estado Omarchy existente. El servidor prepara el snapshot antes de crear la salida headless, traslada el escritorio después de verificarla y ejecuta la recuperación al liberar captura e input. Véase [T13](../../docs/h4-t13-workspaces.md) para comandos de recuperación local y alcance de las pruebas.

## Ampliación T14 (tapa y bloqueo)

Después del parche T13, aplicar [tapa](patches/gliff-v0.5.1-lid.patch) con `git apply --check` y `git apply`; reconstruir el servidor y el host. El host con `--inhibit-lid` concede al motor interactivo autenticado una concesión temporal de transporte y pasa `--lid-continuity`. Gliff activa el helper de tapa solo tras comenzar a emitir cuadros, y lo cierra antes de restaurar la salida. El helper termina la sesión si Omarchy se bloquea y revierte el binding de tapa al liberar la concesión. Véase [T14](../../docs/h4-t14-energia-tapa.md).

## Ampliación T15 (minimización)

Aplicar [minimización Linux](patches/gliff-v0.5.1-minimize.patch) después de T14 y [minimización Windows](patches/gliff-win-v0.6.0-minimize.patch) después de las correcciones H3, con `git apply --check` y `git apply`. Reconstruir ambos motores fijados. La característica opcional `viewport-pause` se negocia en Hello/HelloAck. Con ambos extremos compatibles, el viewport de tamaño cero al minimizar suspende la captura demandada y el envío de video, conserva el modo/encoder y libera las entradas; el Resize positivo al restaurar reanuda el flujo con un frame nuevo y keyframe. El renderer también deja de presentar mientras la ventana está minimizada. Las sesiones anteriores sin la característica conservan el comportamiento compatible; la minimización no emite el Resize reservado sin confirmación de soporte. El contador JSON `sessions[].video_paused` indica la solicitud negociada de pausa.

## Ampliación T16 (recuperación)

Se reutilizan los motores fijados y los parches aprobados hasta T15. Reconstruir `po-link-host`, WPF y `PoLink.VideoBridge` con las fuentes T16. El host supervisa la sesión interactiva mediante una unidad transitoria independiente, recupera el snapshot pendiente al reiniciar y limita la espera TCP ante cortes silenciosos. Windows inicia el renderer y el puente dentro de un Job Object de terminación al cierre del proceso lanzador. Véase [T16](../../docs/h4-t16-recuperacion.md).

## Ampliación T17 (interfaz)

Aplicar [interfaz Windows](patches/gliff-win-v0.6.0-t17-ui.patch) sobre el árbol aprobado T15 mediante git apply --check y git apply. Reconstruir y probar el motor Windows con Rust 1.99.1, según los comandos anteriores. Sin cambios del motor Linux ni del protocolo. La paleta Kanagawa y el título de po-link se aplican al modo interactivo; el lanzador transmite la selección inicial de overlay en PO_LINK_OVERLAY. El menú nativo de sistema ofrece los tres modos; el control de estadísticas existente sigue alternándolos.

El cliente po-link fija el 125% como escala inicial de cada sesión, independientemente del DPI de Windows. El selector nativo conserva las opciones originales del motor. El modo interactivo presenta a escala 1:1 siempre que el frame quepa en el viewport, y conserva márgenes de alineación en lugar de interpolar los píxeles. El mismo layout se usa para el cursor y la presentación. La escala forma parte de la configuración temporal de video; la persistencia de preferencias sigue en T18.

## Ajuste visual durante T20 (nombre e icono)

Después del parche T17, aplicar [identidad visual Windows](patches/gliff-win-v0.6.0-t20-device-identity.patch) con `git apply --check` y `git apply`. Antes de compilar el renderer privado, fijar `$env:PO_LINK_APP_ICON = 'D:\dev\po-link\apps\windows-client\PoLink.Windows\Assets\po-link.ico'` (ajustar la ruta al clon utilizado). Construir y probar con los comandos Cargo Windows anteriores. El lanzador transmite el nombre local mediante `PO_LINK_DEVICE_NAME`; el renderer interactivo lo muestra en la pestaña y título. La dirección de conexión y la autenticación permanecen en el vínculo existente.
