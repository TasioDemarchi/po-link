# H6 — Portapapeles compartido

Ampliación solicitada el 2026-12-23. Base Git `3eb338feb5661fac691ac53fb98bdd3233b1faad`, con cambios T20 locales previos. El portapapeles funciona con el host de usuario de Omarchy y el cliente de Windows en segundo plano, incluso sin abrir escritorio remoto. Reutiliza el vínculo TLS existente y no depende de Gliff, monitores virtuales ni inhibidores adicionales.

## Plan

1. T21 (Linux): contrato de transporte autenticado en 48127, adaptador Wayland para texto UTF-8 y PNG, habilitación local explícita, límites y prevención de ecos. Pruebas de framing, validación, autenticación, revocación y pausa.
2. T22 (Windows): adaptador Win32/WPF en el escritorio interactivo, detectar cambios por secuencia, permitir entradas en el historial local (`Win+V`) si está habilitado, excluir contenidos marcados sensibles y deshabilitar roaming de los datos recibidos. Integrar preferencia por vínculo, bandeja con abrir/pausar/salir y arranque en segundo plano al iniciar sesión si el usuario activa la opción. Reconectar por identidad fijada, independientemente del renderer.
3. T23 (Ambos): integración del control en el widget Omarchy, instalación, prueba de ida/vuelta con texto multilínea Unicode e imagen PNG, historial del sistema, arranque, pausa, bloqueo, revocación, pérdida de red y funcionamiento con/sin sesión remota. Comprobar que no hay eco ni interferencia apreciable en el streaming. Documentar evidencia de ambos binarios y solicitar revisión independiente de la ampliación de seguridad.

## Decisiones y aceptación

- Activación explícita en cada equipo, deshabilitada por defecto, sin nuevos puertos ni secretos. Cerrar/pausar el componente, bloquear el escritorio o revocar el vínculo suspende la transferencia. El contenido marcado privado/sensible se omite; la opción de pausa queda disponible para contenidos sin esa marca.
- Solo selección CLIPBOARD estándar (no PRIMARY), texto plano UTF-8 e imágenes PNG sin pérdidas. Límite 16 MiB por ítem, imágenes de hasta 40 millones de píxeles. Archivos, HTML, formatos propietarios y sincronización del historial previo quedan fuera de alcance.
- Al iniciar o reconectar cada extremo toma su portapapeles actual como referencia y espera cambios nuevos. En cambios concurrentes durante una ronda prevalece Windows; no se compara el reloj de los equipos. Tras aplicar un ítem remoto se registra como referencia local para evitar recircularlo. Se sincroniza el último valor observado, no una cola de historial.
- Los datos viajan únicamente en el canal TLS autenticado, en memoria, sin contenido en logs ni almacenamiento propio. Windows y el gestor de portapapeles configurado en Omarchy podrán registrar las copias recibidas según sus propias políticas. Confirmar en vivo el historial Windows, que tiene límites de formatos y tamaño propios.
- Conexión de portapapeles independiente del video; máximo una por vínculo. Una versión anterior rechaza la negociación de la característica y continúa operando normalmente.

Referencia Windows para la implementación: [Win32 clipboard sequence](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getclipboardsequencenumber), [Clipboard formats](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats), [Clipboard history options](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.datatransfer.clipboardcontentoptions.isallowedinhistory).

## Validación nativa e instalación (2026-12-23)

Entorno: Omarchy/Hyprland 0.57.2, Rust/Cargo 1.100.1; Windows 26H2 con .NET SDK 10.0.405. LAN Ethernet del entorno de pruebas. Se reutilizaron el vínculo DPAPI/TLS, puertos y motor de video existentes. La sesión de uso habitual se cerró de forma ordenada con recuperación del panel físico y watchdog inactivo antes de actualizar. Se actualizó solo el host y widget Linux y la aplicación WPF Windows, con respaldos privados y manifiestos verificados. El renderer y puente de video permanecieron iguales.

| Prueba | Resultado |
|---|---|
| Texto Unicode multilinea, ambos sentidos, cliente en bandeja y video cerrado | PASS exacto incluyendo saltos de línea |
| PNG en ambos sentidos sin video | PASS píxeles Windows y bytes exactos Omarchy |
| Historial Windows (WinRT, habilitado) | PASS texto remoto exacto una sola vez; bitmap remoto nuevo una sola vez, imagen actual pixel-exacta |
| Historial nativo Omarchy | PASS entrada de texto exacta y entrada de imagen con hash coincidente |
| Bitmap normal Windows 3440×1440, con streaming activo | PASS 0 píxeles diferentes al recibir PNG en Omarchy; texto Omarchy→Windows también PASS con renderer activo |
| Pausa desde Omarchy y desde configuración Windows | PASS ambos sentidos en cada caso; reconectar estableció referencias nuevas, siguiente copia sincronizó |
| Marcas de privacidad | PASS selección `wl-copy --sensitive` no llegó a Windows; selección Windows `ExcludeClipboardContentFromMonitorProcessing` no llegó a Omarchy |
| Reinicio real del servicio Linux | PASS cliente reconectó automáticamente con permiso e identidad conservados |
| Bloqueo real Windows y desbloqueo manual | PASS LockWorkStation y LogonUI constatados, canal desconectado; texto copiado durante bloqueo no se reprodujo al desbloquear; siguiente copia sincronizó |
| Bloqueo real Omarchy y desbloqueo manual | PASS `locked`, `sessionLocked` y `secure` verdaderos, ausencia de canal de portapapeles establecido, copia Windows durante bloqueo no se reprodujo al desbloquear; siguiente copia sincronizó |
| Bandeja, instancia única, inicio en segundo plano | PASS arranque `--background`, apertura del acceso directo mostró la instancia original, cierre a bandeja mantuvo transferencia, opción de inicio con Windows habilitó Run de usuario |
| Revocación y autorización | PASS prueba Rust de token no vinculado, permiso local ausente/presente/pausado y revocación; vínculo real conservado durante prueba conjunta |
| Widget Omarchy | PASS validación de plugin, controles locales de estado/activación/pausa y widget registrado con tamaño visible 27×26 |

Validaciones de código: Linux `cargo build --offline --locked`, `cargo fmt --check`, `cargo clippy --offline --locked --all-targets -- -D warnings`, `cargo test --offline --locked` (12 unitarias y 3 de proceso PASS, fixture Windows ignorado por su entorno), fixture de plugin y `bash -n` PASS. Windows `dotnet restore`, `dotnet build` Debug/Release y `dotnet publish -c Release --no-self-contained` PASS, cero advertencias/errores; fixture `--clipboard-check` y regresión `--t18-preferences` PASS. Pruebas nativas interactivas ejecutadas en la sesión Windows por SSH estricto y tareas temporales retiradas. Todos los datos copiados fueron sintéticos, sin leer ni registrar contenidos de usuario en evidencia. Los gestores de historial del sistema conservaron las entradas de prueba según su política.

Identidad de los binarios instalados:

- Windows fuente `0329529510c4426ba02b07d9836aaa8107bf3f11`; SHA-256 DLL `BA393F8A2519FCEA908DC180C971C0392A111CCA7BF05BFB90A69DF1AC0E8D89`.
- Linux fuente sobre `0329529510c4426ba02b07d9836aaa8107bf3f11` más los cambios finales H6 de adaptación/filtrado de archivos y widget de esta publicación; SHA-256 host `df738d0f5bb188446a99433b83e122113d9e471b6c0f41ce8f5e9516196120cb`.
- Evidencia privada y respaldo Windows `D:\dev\po-link-h6-evidence`; respaldo Linux en `~/.local/state/po-link-h6-backup.*`. No se incluyeron credenciales, capturas ni historiales en Git.

Estado final: portapapeles habilitado en ambos extremos; inicio opcional con Windows habilitado a pedido del usuario para el uso en segundo plano; sesión remota reabierta, 1440×900 escala 1,25. Umbral de transferencia de po-link de 16 MiB; el historial Windows tiene su propio límite de 4 MB por elemento y 25 entradas según [Microsoft](https://support.microsoft.com/es-es/windows/apps/using-the-clipboard). El test de pérdida de transporte se ejecutó mediante reinicio real del host; no se hizo una nueva conmutación física Ethernet/Wi-Fi, reinicio de Windows ni rotación del vínculo real. El historial de imagen Windows se verificó mediante presencia de una única entrada Bitmap nueva y comparación de píxeles del portapapeles actual; la extracción del stream de historial mediante PowerShell no estuvo disponible. Se sincroniza la última selección observada en rondas de aproximadamente un segundo; no se transmite cada cambio intermedio y copias idénticas consecutivas en Linux pueden deduplicarse. Queda la revisión independiente obligatoria de H6 antes del cierre del hito.

## Correcciones P1 de revisión (2026-12-23)

Informe [H6 CHANGES_REQUIRED](h6-review.md), objetivo revisado `c0e4fd47397c3bb7aad6cdd0c79d327145d3aeff`. Ambos hallazgos fueron confirmados contra ese código.

- **Selección sensible entre inspección y lectura.** El lector de la base ejecutaba `wl-paste --list-types` y luego otro `wl-paste --type ...`, de modo que los formatos de una selección pública podían autorizar la lectura de una selección sensible posterior. Ahora [el adaptador Wayland](../apps/linux-host/src/clipboard/wayland.rs) recibe exclusivamente del mismo `ext_data_control_offer_v1` cuyos MIME inspeccionó, excluye formatos sensibles y de archivos antes de pedir bytes, y comprueba mediante una barrera posterior que la oferta continúa vigente. Un reemplazo durante la lectura descarta los bytes y termina el canal; la reconexión establece una nueva referencia.
- **Timeout inicial.** En la base, los dos procesos podían devolver `Ok(None)` al fallar, incluido el timeout, y `synchronize` lo aceptaba como referencia inicial. Ahora una captura confiable distingue el evento explícito de selección ausente o una oferta no admitida del error de captura. Un timeout de tres segundos, una oferta perdida o datos ilegibles propagan un error de I/O y cierran el canal antes de la respuesta de disponibilidad. Una vez que la captura se recupera, el cliente reconecta y el valor preexistente se convierte en referencia sin transferirse.

Las [regresiones](../apps/linux-host/src/clipboard/regression.rs) usan un compositor `ext-data-control` aislado con un socket temporal, datos sintéticos y el bucle de sincronización y framing de producción sobre un par de sockets Unix. El receptor mantiene su contenido sintético y lo reemplaza únicamente cuando recibe un frame con datos. El primer escenario fuerza el reemplazo público→sensible exactamente al solicitar los bytes (o al abrir la segunda conexión del lector anterior), comprueba que se descartó también la oferta pública invalidada y que jamás se solicitaron bytes de la sensible. El segundo deja abierto el descriptor de transferencia inicial hasta que vence el plazo, comprueba `TimedOut` antes de confirmar disponibilidad y recupera la misma selección preexistente sin ninguna nueva copia. Ambos comprueban que el receptor conserva su contenido y recibe correctamente la siguiente copia pública. La tercera prueba verifica la referencia explícitamente vacía, una imagen PNG con formatos múltiples y la ausencia de duplicados.

| Regresión | Lector original de `c0e4fd4` | Working tree corregido |
|---|---|---|
| `public_offer_replaced_by_sensitive_during_capture` | FAIL: el receptor recibió bytes sensibles | PASS: descarte, ningún pedido de bytes sensibles, nueva copia pública recibida |
| `initial_timeout_cannot_replay_preexisting_selection` | FAIL: el receptor recibió el contenido anterior | PASS: timeout previo a disponibilidad, referencia nueva sin replay, nueva copia pública recibida |
| `explicit_empty_baseline_and_png_copy` | PASS | PASS |

Se ejecutaron las mismas regresiones definitivas sobre una copia temporal de la base con únicamente el punto de inyección de prueba y las dependencias del fixture, conservando el lector original. `cargo test --offline --locked clipboard::regression` finalizó 101 (2 FAIL, 1 PASS), con los dos fallos de igualdad del receptor previstos. Evidencia sintética en `/tmp/po-link-h6-p1-baseline.1Ed8g1/regressions-final.log`. Con el lector corregido las tres regresiones pasan. `cargo fmt --check`, `cargo build --offline --locked`, `cargo clippy --offline --locked --all-targets -- -D warnings`, `cargo test --offline --locked` (15 unitarias y 3 de proceso PASS, fixture Windows nativo ignorado), `cargo run --offline --locked` con socket Unix aislado (hello V1 y parada limpia PASS), fixture del plugin y `git diff --check` PASS.

Hyprland 0.57.2 anuncia `ext_data_control_manager_v1` versión 1 según `gliff-probe protocols`. Se reutilizan las versiones `wayland-client 0.31.15` y `wayland-protocols 0.32.13` del inventario instalado de Gliff; `wayland-server 0.31.14` es dependencia de desarrollo para el compositor sintético. Crates resueltos íntegramente desde la caché con lockfile y sin instalar paquetes. No cambian el protocolo de red ni el código Windows. La sesión remota real y las instalaciones anteriores se conservaron, de modo que la evidencia nueva corresponde a la compilación Linux y al compositor aislado, no a una nueva prueba gráfica entre equipos. Host compilado SHA-256 `902b4025ae9f2a33a29a98dbc46df816a95c39cace057fbb2258950d7a6efbe9`; el host instalado continúa en la versión T23 anterior. Cambios en el working tree de Omarchy, sin commit/push. H6 requiere nueva revisión independiente antes de su cierre.

## Corrección P1 de segunda revisión (2026-12-23)

Base Git `c0e4fd47397c3bb7aad6cdd0c79d327145d3aeff`, con las dos correcciones P1 anteriores conservadas en el working tree. El hallazgo proporcionado por el usuario se confirmó en `clipboard/wayland.rs`: una captura local íntegra de PNG que superaba el límite de 40 millones de píxeles, aun dentro de los 16 MiB, llegaba a `Item::new`. Este validador devolvía `InvalidData`, cerrando el canal antes de confirmar la referencia inicial e impidiendo enviar cambios desde Windows mientras siguiera seleccionada esa imagen.

Se comparte la validación de cabecera PNG y el cálculo de píxeles entre recepción y captura. La clasificación local, solo después de leer y confirmar la vigencia de la oferta, devuelve ausencia de ítem para un PNG sobredimensionado. La referencia puede quedar establecida y se conservan las rondas de sincronización y la aplicación de cambios remotos. La recepción de frames sigue rechazando imágenes de más de 40 millones de píxeles y los límites de bytes, los errores de lectura y la invalidación de la oferta conservan su tratamiento anterior.

Regresión `clipboard::regression::oversized_local_png_keeps_channel_ready_for_incoming_text` con [PNG sintético válido 8192×5000](../apps/linux-host/src/clipboard/fixtures/oversized-8192x5000.png), 40.960.000 píxeles y 5.059 bytes. Se generó con escala de grises de un bit, scanlines negras con filtro 0, compresión zlib nivel 9 y CRC de cada chunk PNG. Dimensiones verificadas con `file` e ImageMagick; validación completa de CRC, IHDR e IDAT descomprimido (5.125.000 bytes de scanlines) con Python estándar. La prueba usa el compositor Wayland aislado, `synchronize` y el framing de producción. El peer sintético representa Windows y el callback de aplicación actualiza la selección del compositor de prueba únicamente al recibir el texto entrante, comprobando que el PNG seguía seleccionado en ese momento.

| Escenario | Antes de corregir | Después |
|---|---|---|
| Referencia inicial de PNG sobredimensionado | FAIL (exit 101, peer `ConnectionReset`, host `InvalidData`) | PASS, respuesta de disponibilidad vacía |
| Rondas sin nuevas copias con la imagen presente | Bloqueadas por el cierre previo | PASS, el receptor conserva su contenido y el PNG sigue local |
| Texto entrante por el mismo canal, sin sustituir previamente el PNG | Bloqueado por el cierre previo | PASS, texto aplicado en la selección sintética y sin eco |
| Recepción por red del mismo PNG sobredimensionado | Rechazado con `InvalidData` | Rechazado con `InvalidData` |
| Selección sensible reemplazada durante la lectura y timeout inicial de la primera revisión | PASS en working tree previo | PASS, ambos cierres conservados |

`cargo test --offline --locked clipboard::regression` (4 PASS); `cargo fmt --check`, `cargo build --offline --locked`, `cargo clippy --offline --locked --all-targets -- -D warnings` y `cargo test --offline --locked` (16 unitarias + 3 de proceso PASS, 1 fixture Windows ignorado), `cargo run --offline --locked` con socket aislado, hello V1 y parada limpia PASS, fixture plugin y `git diff --check` PASS. Host compilado SHA-256 `a0fc53336b2587695763e452e59e47a967e61c907bae7c4d1a8f18f2ab9dca98`; binario Linux instalado permanece en `df738d0f5bb188446a99433b83e122113d9e471b6c0f41ce8f5e9516196120cb`. Hyprland 0.57.2, Rust/Cargo 1.100.1. Sin dependencias nuevas respecto del working tree previo. Las pruebas nuevas corresponden al compositor aislado y al peer sintético en Omarchy, sin ejecución nueva en Windows ni prueba entre equipos reales. Se verificó el servicio habitual activo y la sesión remota conservada. Sin instalar, commit ni push. H6 sigue pendiente de revisión independiente.

## Cierre de revisión independiente (2026-12-23)

El usuario confirmó la aprobación de la revisión independiente (APPROVED) del working tree sobre `c0e4fd47397c3bb7aad6cdd0c79d327145d3aeff`, con las tres correcciones P1 y sus regresiones. La confirmación se recibió por conversación, sin un informe final adicional. El [informe de la primera revisión](h6-review.md) queda como antecedente histórico. H6 se considera completado en código y revisión. Las validaciones nativas anteriores y las pruebas aisladas de las correcciones permanecen documentadas en sus respectivas secciones. Al momento de la aprobación, la publicación, sincronización e instalación de la versión corregida estaban pendientes de autorización y los equipos conservaban las instalaciones de T23.

## Publicación e instalación de las correcciones (2026-12-23)

El usuario autorizó el commit, push, sincronización e instalación de la versión aprobada. Código publicado en `43ba731547610c76e4b62b818bc33df829e4c247`; ambos clones hicieron fast-forward a esa referencia con árboles limpios. Rust 1.100.1 en Hyprland 0.57.2 y .NET 10.0.405 en Windows verificados. `cargo fmt --check`, build/Clippy/test offline locked (16 unitarias y 3 de proceso PASS, fixture Windows nativo ignorado), fixture plugin y diff check PASS. Una compilación Linux con directorio de destino nuevo reprodujo exactamente el hash de la compilación aprobada.

- Host Linux actualizado y ejecutado desde `~/.local/lib/po-link/po-link-host`, SHA-256 `a0fc53336b2587695763e452e59e47a967e61c907bae7c4d1a8f18f2ab9dca98`. Inventario de dependencias y avisos de licencia actualizados conforme al instalador; manifiesto PASS. Motor Linux `8e211893e23ba7273e726036ed1dc1819a0ef281099d89e2b8a6db429bbbb57a`, unidad systemd y widget sin cambios de código.
- Windows no requirió sustituir sus binarios porque su fuente permanece idéntica desde `0329529510c4426ba02b07d9836aaa8107bf3f11`. Manifiesto PASS, WPF `BA393F8A2519FCEA908DC180C971C0392A111CCA7BF05BFB90A69DF1AC0E8D89`, renderer `30FB5E5ECA2111ABE778EAC4C8AD436A4B5D8AF18219ACB821D2B0D2A25C986A`, puente `F978CA24A399063E79489F56F5B19BAF0EADB2336BAFC0404D451D5B2BC0FDEE`.
- Cierre ordenado del video y recuperación del panel antes de actualizar. Respaldo de la instalación previa en `~/.local/state/po-link-h6-approved-backup.WOSDe0/previous-app`; identidad cifrada y permiso de clipboard verificados por hashes iguales antes y después. Se mantuvo la aplicación Windows en segundo plano.

Pruebas nativas de la instalación corregida, ejecutadas con contenido sintético y usando el vínculo existente:

| Prueba | Resultado |
|---|---|
| Reconexión con PNG 8192×5000 seleccionado en Omarchy, previa pausa/reanudación del portapapeles | PASS, Windows conservó su texto de referencia |
| Texto Windows→Omarchy mientras seguía seleccionado el PNG | PASS, misma conexión TLS antes y después |
| Texto Unicode Omarchy→Windows | PASS exacto |
| Imagen PNG normal en ambos sentidos | PASS comparación de píxeles Windows y bytes exactos Linux |
| Selección `wl-copy --sensitive` | PASS, Windows conservó su imagen |
| Reapertura de sesión interactiva | PASS, ventana recuperada a ubicación previa y salida gliff-1 1690×1370 escala 1 |

Las primeras verificaciones de referencia e imagen normal no fueron concluyentes porque las selecciones cambiaron durante la prueba; al repetirlas con contenido controlado y único, los resultados fueron PASS. Las regresiones de carrera sensible y timeout inicial mantienen su evidencia determinista con compositor aislado. No se repitió la prueba física de bloqueo ni la conmutación de red. Después de finalizar la validación, el usuario informó que Windows ya no estaba disponible para nuevas pruebas. H6 completado y desplegado.
