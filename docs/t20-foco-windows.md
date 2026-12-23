# T20 — Liberación de foco y teclado en Windows

Fecha: 2026-12-21. Base Git `3eb338feb5661fac691ac53fb98bdd3233b1faad`, sobre los ajustes T20 anteriores aún sin publicar.

## Incidencia

El usuario reportó que la ventana de Windows mostraba un cuadro de texto con el cursor activo, pero las entradas seguían llegando a Omarchy, incluso después de minimizar po-link. Se comprobó el renderer instalado `30beb805bd71da40b6263e00999b42bb72e37709df24ce39618e69a31e24376c` y su arranque con `--grab-follows focus`. Los logs del incidente mostraban transiciones a modo Off y eventos de minimización/restauración. Antes del cierre autorizado, una consulta nativa confirmó Windows Terminal como ventana foreground y un HWND distinto del renderer. Una muestra anterior del contador de captura aún indicaba Grab, mientras que el estado final fue Off con cero teclas/botones retenidos. Se cerró la sesión de forma normal, con recuperación H4 preparada y panel físico restaurado.

En las pruebas controladas de la versión anterior se abrió una ventana de texto sintético de Windows y un objetivo GTK en Omarchy. Al cambiar de foco y minimizar, el testigo Windows recibió B/C/E/F, mientras el objetivo remoto recibió A/D/G y sus liberaciones. La fuga sostenida reportada no se reprodujo. El código permitía encolar la liberación después de esperar hasta 500 ms por el cierre del hook, y el worker de sesión no verificaba de nuevo el foco al consumir entradas previamente encoladas. Se reforzaron ambos puntos para reducir los riesgos de entradas tardías.

## Corrección

[Parche de foco T20](../apps/video-engine/patches/gliff-win-v0.6.0-t20-focus-safety.patch) sobre el renderer aprobado con parches hasta identidad visual T20:

- Cierra el gate de teclado y encola `ReleaseInput` antes de esperar el cierre del hook. Notificaciones Win32 `WM_ACTIVATE` inactiva y `WM_ACTIVATEAPP` falsa disparan la liberación además de `WM_KILLFOCUS` y minimización.
- Una notificación `WM_SETFOCUS` solo arma la captura si el HWND posee realmente el foco. Se conservan el chequeo de foco del hook y el polling.
- El worker de sesión po-link vuelve a comprobar el foco antes de consumir comandos de entrada encolados (teclas, puntero, rueda y procesamiento diferido). Fuera del foco los sustituye por una liberación idempotente. Los comandos de video, desconexión y liberación se conservan.

## Resultados

- Compilación Release nativa Windows Rust 1.99.1, build offline y tests Cargo PASS: 1346 pruebas biblioteca, 35 integración, cero fallos, incluida nueva regresión de entrada encolada. El icono extraído de 32 px coincide píxel por píxel con el ICO de po-link.
- Prueba conjunta autorizada con cliente Windows, objetivo GTK y host Omarchy reales por Wi-Fi. Reproducción con versión previa y repetición con el renderer nuevo. Con el renderer activo, A retenida se observó en el remoto; Windows recibe inmediatamente B al clicar el cuadro local y después C, con captura apagada y cero teclas/botones retenidos una vez publicada la estadística siguiente. Al volver al renderer, D llega al remoto. Al minimizar, el testigo local recibe E/F, el HWND se confirma minimizado y la captura apagada. Restaurar y recuperar foco permite G remoto. El objetivo GTK registró únicamente los Down/Up esperados de A/D/G (y repeticiones de A antes de liberarla); cero B/C/E/F. La ventana local contiene exactamente `bcef`. Cierre voluntario, restauración eDP-1 2880×1800 escala 2, DPMS activo y watchdog finalizado. Objetivo GTK, tareas temporales y fallback retirados.
- Se reemplazó únicamente el renderer de la instalación privada de Windows, comprobando antes y después el manifiesto SHA-256 completo y conservando DPAPI, inscripción y preferencias byte por byte. Binario instalado `30fb5e5eca2111abe778eac4c8ad436a4b5d8af18219acb821d2b0d2a25c986a`. Host Linux anterior intacto (`b1017db7ba1c1ab92fd964190be0f63ea0249f50ed7853270a49621f37d5a240`). Cliente instalado iniciado y listo para conectar.

Reproducción: [tests/integration/t20-focus-windows.ps1](../tests/integration/t20-focus-windows.ps1) con directorio de evidencia y renderer fijado, ejecutado como tarea interactiva Windows en escritorio libre y vínculo autorizado. Abrir [objetivo GTK](../tests/integration/t11-resize-target.py) con `--focus-test` mediante unidad temporal de usuario independiente; tras aparecer `gliff-1`, verificar su identidad y enfocar únicamente dicho objetivo, crear `Target.ready` en el directorio Windows. Comparar las letras sintéticas del testigo local y los eventos del objetivo remoto. Preparar recuperación independiente y coordinar uso del escritorio con el usuario. Evidencia privada Windows `D:\dev\po-link-t20-focus-evidence`: BeforeClose.json, baseline2, fixed, build.log, Install.done y renderer anterior. Evidencia remota privada referenciada en `/tmp/po-link-focus-baseline2` y `/tmp/po-link-focus-fixed`.

No se acredita reproducción exacta del fallo intermitente ni se cierra T20. La corrección de foco debe verificarse durante el uso habitual del usuario y conservar la revisión de seguridad/entradas H3 antes del cierre integral. Sin commit/push.
