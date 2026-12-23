# H5 — T19 Instalación privada

Fecha: 2026-12-21. Base Git común `da44fa446b750aed0e90cbb58b775341b1f13641` (T18). Objetivo working tree Omarchy. Windows y Omarchy comprobados nativamente; Windows se operó por SSH estricto y tareas interactivas del usuario.

## Modalidad de distribución

Instalación de desarrollo privada y por usuario en ambos equipos, reproducible desde el repositorio y los motores Gliff compilados localmente. No se publican ni empaquetan binarios del códec. Los parches fijados, versiones, orden de aplicación y compilaciones están en [motor de video](../apps/video-engine/README.md). Linux Gliff 0.5.1 `fc8cb3bf7e940ac8820ca16efb3735c150283061`, Rust 1.100.1; Windows Gliff 0.6.0 `46fed40bce8c18294b7330fc767c084b2d0d33cb`, Rust 1.99.1, MSVC y NASM 3.02. WPF y puente: SDK 10.0.405 y Desktop Runtime 10.0.16 x64. El instalador recibe los ejecutables locales construidos con los parches aprobados y la ruta de sus fuentes (LICENSE/NOTICE), registra hashes y no obtiene un motor de terceros automáticamente.

Gliff MIT y OpenH264 BSD-2-Clause, con código OpenH264 vinculado a los motores. Los instaladores conservan LICENSE/NOTICE upstream, inventarios Cargo y archivos de licencia/avisos disponibles en la caché de las dependencias exactas (262 archivos Linux, 199 Windows). Windows usa el inventario transitivo MSVC fijado en T9; Linux genera los árboles normal/build de ambos paquetes. El runtime .NET preexistente permanece bajo su propia distribución. La FAQ oficial [OpenH264 de Cisco](https://www.openh264.org/faq.html) limita su cobertura a los módulos distribuidos por Cisco conforme a sus condiciones; los binarios Gliff compilados localmente no tienen esa cobertura por la mera licencia del código. Para V1 privada se elige instalación desde fuentes y artefactos locales de cada equipo. La redistribución pública de binarios H.264 y un paquete comercial siguen sujetos a resolver las obligaciones aplicables, incluidos avisos transitivos completos y patentes. Esta decisión no implica una autorización legal de distribución pública.

## Linux (Omarchy)

Desde el clon po-link, con herramientas/caché aprobadas instaladas y sesión gráfica iniciada, tapa abierta:

```bash
./scripts/install-linux.sh install 192.168.68.59/22 /ruta/gliff/target/release/gliff-server /ruta/gliff
systemctl --user status po-link-host.service
~/.local/lib/po-link/po-link-host --socket "$XDG_RUNTIME_DIR/po-link/control.sock" --local pair_status
```

El lanzador nativo de Omarchy muestra **po-link** en el menú de aplicaciones. Abre un terminal de administración local con estado, inicio/detención del servicio, generación de consentimiento Windows y revocación con confirmación. Cerrar el terminal deja al servicio en su estado actual. El acceso directo se instala y retira con el mismo script (`~/.local/share/applications/po-link.desktop`).

La unidad de usuario se instala en `~/.config/systemd/user/po-link-host.service`, habilitada en `graphical-session.target`, sin sudo. El directorio de aplicación es `~/.local/lib/po-link`; la dirección LAN explícita está en `host.env`. Desde el ajuste T20, `PO_LINK_LAN` admite varias direcciones privadas con prefijo separadas por comas, en orden de preferencia. El servicio selecciona una dirección disponible y reintenta automáticamente si desaparece. Configurar las direcciones reservadas de cada interfaz autorizada. Puertos 48126 UDP/TCP y 48127 TCP limitados al enlace LAN mediante el host y las reglas UFW que el usuario autorice manualmente. El instalador no toca firewall, protecciones, UWSM ni configuración Hyprland. El socket queda en `%t/po-link/control.sock`, la identidad en `%S/po-link`, ambos privados (0700), con UMask 0077, NoNewPrivileges, KillMode=mixed, parada de 60 s y recuperación H4. Al detener el servicio se suelta el inhibidor de tapa. Para generar consentimiento, sustituir `pair_status` por `pair_prepare`; para revocar, `pair_revoke`.

```bash
systemctl --user stop po-link-host.service
systemctl --user start po-link-host.service
./scripts/install-linux.sh uninstall
```

La desinstalación deshabilita y detiene el servicio, espera recuperación independiente y rechaza borrar binarios si queda snapshot pendiente. Retira unidad, archivos instalados y socket. Mantiene la identidad en el directorio de estado para reinstalación; revocar antes de retirar si se desea invalidar el vínculo. La eliminación deliberada del estado privado se realiza solo después de revocar, detener y comprobar ausencia de recuperación, si el usuario desea perder la identidad. Mantener el snapshot independiente de H4 para recuperar cualquier transacción pendiente.

## Windows

Desde PowerShell, usuario normal, después de construir el renderer local según las instrucciones del motor:

```powershell
powershell -NoProfile -File .\scripts\install-windows.ps1 -Action Install `
  -Renderer D:\ruta\gliff-windows.exe -GliffSource D:\ruta\gliff `
  -DotnetRoot "$env:LOCALAPPDATA\po-link\tools\dotnet-10.0.405"
```

Si la política local impide ejecutar scripts, se puede usar `-ExecutionPolicy Bypass` para esa única invocación del script local revisado. Se publican WPF y puente en Release framework-dependent; la raíz .NET queda configurada únicamente en el lanzador. Aplicación en `%LOCALAPPDATA%\po-link\app`, acceso directo **po-link** en Inicio, `launch.cmd` configura rutas absolutas al renderer/puente privado. No se modifican PATH global, políticas permanentes, registro ni firewall. Se conservan preferencias y vínculo del usuario en el directorio superior. Cerrar el cliente y el renderer antes de desinstalar.

```powershell
powershell -NoProfile -File .\scripts\install-windows.ps1 -Action Uninstall
```

Ambos instaladores rechazan una instalación existente para evitar sobreescritura. Para actualizar, desinstalar y reinstalar; preferencias, vínculo y runtime local permanecen. Si se desea eliminar datos, revocar el vínculo desde la aplicación y, una vez cerrada, eliminar explícitamente solo `preferences.v1.json`; no borrar el directorio padre completo, que también contiene herramientas.

## Evidencia nativa

- Windows 26H2 build 26300, SDK 10.0.405. `dotnet publish` Release de ambos proyectos con restore local y código 0. `dotnet test -c Release --no-build` código 0 (sin suite WPF). Instalación de prueba, acceso directo real por UI Automation en escritorio interactivo. Se ejecutó la fase `Linked` del comprobador [T18](../tests/integration/t18-preferences-windows.ps1) con una variante de acceso directo, incorporada al comprobador como `-InstalledShortcut`, sin variables de rutas de motor del entorno de prueba. Se comprobó el proceso bajo `%LOCALAPPDATA%\po-link\app`. PASS sesión 30 manual/detallado, overlay persistente mientras activa, sesión 60 automática tras reinicio, revocación y rechazo de pin/token desconocido y revocado. Cierres normales con cero decode/drain; recuperación verificada. Evidencia privada `D:\dev\po-link-t19-evidence\Linked.done`, `Linked.log`, `revocation.log`, `video-30-detailed.json`, `video-60-basic.json`, `po-link-video-*.json`, `installed-SHA256SUMS`.
- Linux Omarchy 4.6.1, Hyprland 0.57.2, cargo 1.100.1. `cargo build --offline --locked`, `cargo fmt --check`, `cargo clippy --offline --locked --all-targets -- -D warnings` y `cargo test --offline --locked` (7/7). Instalación y arranque con unidad real, `systemctl --user is-enabled` enabled, activo, bind LAN únicamente en 192.168.68.59/22, `NoNewPrivileges=yes`, UMask 0077, directorios runtime/state. Reinicio y reinstalación conservaron identidad TLS y vínculo revocado. `systemd-analyze --user verify` con binario instalado exitoso. Watchdog independiente T19 armado antes del video, retirado después de recuperar monitor, aplicaciones y cinco hashes. Baseline privado en la carpeta indicada por `/tmp/po-link-t19-current`. SHA-256 host `38fd58ce1e8ea0e5fc3c73a2fe1d445b7c351bdf58996dab81e793f6d0dd4455`, Gliff Linux `21fb1deb0c1b61e19bc0caa2441b2d671ba103290ea5bce4c275ad4f1b28a3a6`, Gliff Windows `71156458E057FEE693C8B921BE606991162D70D2BD0773979626F1395112120B`. WPF Release DLL `37569F484230B93D7789F4B8998287B43E577EEA4B9695D283F172B2C9FA543B`, puente Release DLL `72BB293ED229FAE454E10C74968A420B433FDAAE3203929DAB7AFFB4F8447A75`.
- Desinstalación Linux comprobada, unidad/directorio/binarios/socket/escuchas retirados, identidad retenida, inhibidores originales. Windows comprobó aplicación/acceso directo retirados, vínculo ausente tras revocación, hash de preferencias exacto conservado. Reinstalación final de ambos con avisos y hashes verificados. Se retiraron preferencias de ensayo (estado inicial ausente) y tarea Windows. Host instalado/habilitado para siguiente inicio gráfico, detenido al finalizar para conservar política energética original, sin escuchas ni snapshot pendiente. La identidad generada durante instalación permanece sin vínculo; Windows instalado con defaults T18. Retiro de reglas UFW temporales de T18 solicitado y todavía sin confirmación; los scripts no las gestionan. Arranque efectivo al cerrar/iniciar sesión gráfica y aceptación integral prolongada quedan para T20; la relación de activación y reinicio nativos se comprobaron en T19.

Añadido el acceso directo Omarchy a pedido del usuario. `desktop-file-validate` exitoso, apertura nativa mediante `gtk-launch po-link` confirmada en Hyprland (ventana `org.omarchy.host-menu`, título `po-link`), prueba de inicio y detención desde el menú sin generar código de vinculación.

T19 completada según aceptación de instalación/desinstalación privada reproducible y recuperación. T20 pendiente de autorización; sin commit/push de T19.
