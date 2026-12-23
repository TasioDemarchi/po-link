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
