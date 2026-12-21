# H5 — T18 Configuración

Fecha: 2026-12-21. Base común Windows/Omarchy: `a5b433495c74dd50e87f0c3862c4143c14ec03e4`. Objetivo: working tree Windows `D:\dev\po-link`. Host y motor aprobados de H4/T17 sin cambios de código en esta tarea.

## Comportamiento

- Configuración disponible aun sin dispositivo vinculado. El inicio verifica el vínculo DPAPI mediante TLS 1.3; solo abre automáticamente el renderer si el usuario habilitó la opción y la autenticación es válida. Cerrar el renderer vuelve al inicio sin reapertura automática.
- Preferencias por usuario en `%LOCALAPPDATA%\po-link\preferences.v1.json`, con versión 1 y valores predeterminados `auto_connect=false`, `video_fps=60`, `overlay=basic`. Escritura atómica; valores desconocidos, inválidos o archivo corrupto producen aviso y valores seguros. La huella, IP y token permanecen en el mecanismo de vínculo existente (DPAPI); el JSON de preferencias contiene exclusivamente los cuatro campos indicados.
- Los selectores 30/60 y oculto/básico/detallado se conservan entre ejecuciones. El cambio de overlay dentro de la sesión se sincroniza desde las estadísticas reales durante la sesión y al cierre. Escala remota inicial 125%, geometría nativa y ruta de color 4:4:4 aprobada en T17 se conservan. La revocación local y remota conserva el control TLS aprobado; el rechazo autenticado retira el vínculo y mantiene preferencias.

## Validaciones nativas

Windows 26H2 build 26300, .NET SDK 10.0.405; Omarchy Hyprland 0.57.2, Rust/Cargo 1.100.1. Ejecutados restore y build de WPF, puente y comprobador (0 advertencias/errores), `dotnet test apps/windows-client/PoLink.Windows/PoLink.Windows.csproj --no-build` (código 0; sin suite de tests WPF) y comprobador `--review-video-lifecycle` (4 PASS: salida normal, error, kill, fallo de arranque). En Omarchy, desde `apps/linux-host`, `cargo build --offline --locked`, `cargo fmt --check`, `cargo clippy --offline --locked --all-targets -- -D warnings`, `cargo test --offline --locked` (7/7).

Comprobador de preferencias: `dotnet run --project tests/integration/t7-windows/T7.WindowsChecks.csproj --no-build -- --t18-preferences`. PASS 12 combinaciones, defaults sin archivo, ocho archivos inválidos, rechazo de valores inválidos al guardar, campos exactos y ausencia de temporales.

| Ensayo conjunto | Resultado |
|---|---|
| UI sin vínculo, seleccionar 30/detallado/auto, reiniciar | PASS preferencias conservadas, sin acceso automático |
| UI vinculada, abrir manualmente 30/detallado | PASS renderer real, cap 30 |
| Overlay del renderer oculto mientras está abierto | PASS guardado durante sesión y reflejado al cierre |
| Configurar 60/básico/auto y reiniciar WPF | PASS inicio automático, cap 60, geometría 1440×900 stream/vista, escala 125% |
| Cambiar overlay a detallado, cerrar | PASS guardado; cierre normal de ambos ensayos, 55 y 98 frames, cero errores decode/drain |
| Revocar desde WPF y reiniciar | PASS pin incorrecto y token desconocido rechazados, token revocado rechazado, DPAPI retirado, preferencias conservadas, sin acceso posterior |
| Revocar desde Omarchy durante sesión real | PASS restauración del monitor físico, aplicaciones y cinco hashes; vínculo DPAPI retirado, sin apertura automática al reiniciar |

Son pruebas funcionales cortas de selección y persistencia de cadencia. La medición sostenida a máxima resolución y aceptación integral de rendimiento quedan para T20; se reutiliza la ruta 4:4:4 verificada en H3/T17.

## Reproducción y evidencia

En Windows ejecutar `tests/integration/t18-preferences-windows.ps1` en escritorio interactivo, con `-Phase Unlinked`, `Linked` y `ActiveRevoke`, directorios de evidencia separados y parámetros `-Directory`, `-DotnetRoot`, `-Renderer`, `-Bridge`, `-ClientDll`, `-CheckerDll`. Usar credenciales de ensayo independientes y verificar previamente ausencia de vínculo/preferencias reales del usuario. Para las fases vinculadas iniciar el host aislado con `--inhibit-lid --lan 192.168.68.59/22 --state-dir <directorio>/state --socket <directorio>/control.sock` y vincular mediante consentimiento real. ActiveRevoke espera `active-revoke.ready`; desde Omarchy ejecutar `po-link-host --socket <directorio>/control.sock --local pair_revoke`, comprobar recuperación y crear `active-revoke.go` con el resultado. Preparar temporizador externo de recuperación y registrar monitor, ventanas, hashes e inhibidores antes de iniciar.

Artefactos locales fuera de Git: `D:\dev\po-link-t18-build\evidence\Unlinked.done`, `linked-final\Linked.done`, `Linked.log`, `revocation.log`, `video-30-detailed.json`, `video-60-basic.json`, estadísticas finales `po-link-video-*.json`, `active-revoke\ActiveRevoke.done`, `Linked.log`, `active-revoke.go`, `final-test-preferences.json`. Todos los marcadores finales PASS. Omarchy: `/tmp/po-link-t18-9Id0CF` (baseline, recuperación, estado aislado; contiene material privado de ensayo, no incorporar a Git). SHA-256 binarios usados:

- Host Linux `38fd58ce1e8ea0e5fc3c73a2fe1d445b7c351bdf58996dab81e793f6d0dd4455`.
- Gliff Linux `21fb1deb0c1b61e19bc0caa2441b2d671ba103290ea5bce4c275ad4f1b28a3a6`.
- Gliff Windows `71156458E057FEE693C8B921BE606991162D70D2BD0773979626F1395112120B` (T17).

- WPF Windows `124DCCAB1DC0C7B9DA4492D88BAFC3C66F6D81594EA5CC7604CEA50CD09ACB54`.
- Puente Windows `DD74F027779DC8742E6C60AF54F6753486474881C106477839F342C32AE5501F`.

Se usó SSH con verificación estricta de identidad. Al terminar: eDP-1 2880×1800 escala 2, tres ventanas originales, cinco hashes e inhibidores coincidentes, recuperación y host detenidos, temporizador inactivo, puertos libres, vínculo y preferencias temporales borrados, tarea programada retirada. Retiro de tres reglas UFW temporales solicitado al usuario (sudo interactivo). Instalación y validación integral reservadas para T19/T20. Sin commit ni push.
