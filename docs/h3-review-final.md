# REVIEW — H3 · Segunda revisión independiente

Fecha de revisión: 2026-12-21

**Veredicto: APPROVED**

- Base: `1e964e372f05a8c9695fd18bf7d700896c3700d3`
- Objetivo: `5919dd3563e1f0791804c9b5f06b0f8425a1f76b`
- Alcance: T9–T12 y correcciones posteriores a la [primera revisión](h3-review.md), con foco en los tres hallazgos y regresiones asociadas.

## Hallazgos

Sin hallazgos relevantes pendientes. Los tres hallazgos de la primera revisión se consideran resueltos.

| Hallazgo anterior | Comprobación |
|---|---|
| P1 · Protección de bloqueo de Windows | `apps/windows-client/PoLink.Windows/Network/VideoLauncher.cs:38` fija `--super-l chord`. El parche de revisión bloquea cambios de menú que contradicen los flags. Los siete estados registrados de `DisableLockWorkstation` conservan el valor original ausente; el menú Send Win+L está deshabilitado y desmarcado (flags 1). |
| P2 · Color al reconectar | El mismo lanzador fija `--sharp-colour`. `apps/video-engine/patches/gliff-win-v0.6.0-h3-review.patch` aplica la precedencia sobre las preferencias guardadas en cada conexión y deshabilita su edición. El servidor conserva la exigencia Dual420. Menú nativo marcado y deshabilitado (flags 9), reconexión id 0 → 1, 722 presentaciones 4:4:4, ninguna 4:2:0 ni errores de decode. |
| P3 · Directorios temporales | `VideoLauncher.cs:42–56` registra la limpieza al salir y gestiona fallos de inicio; `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:166–186` espera el cierre del renderizador al cerrar WPF. Cuatro casos nativos de ciclo de vida aprobados y directorio de la sesión gráfica eliminado, con estadísticas de ensayo conservadas externamente. |

## Validación

| Comprobación | Resultado |
|---|---|
| Host Linux, `cargo build --offline --locked` | Correcto |
| Host Linux, `cargo fmt --check` | Correcto |
| Host Linux, `cargo clippy --offline --locked --all-targets -- -D warnings` | Correcto |
| Host Linux, `cargo test --offline --locked` | 6/6 aprobadas al repetir fuera del sandbox, que impedía el socket Unix de prueba |
| Windows nativo, Gliff | Logs existentes de compilación y prueba final: 1341 pruebas de biblioteca y 35 de integración aprobadas |
| Windows nativo, WPF, puente y comprobador | Logs existentes de tres builds exitosos y cuatro casos PASS del ciclo de vida |
| Regresión de foco y overlay | JSON nativos existentes confirman Alt+Tab, grab true → false → true, entradas retenidas 1/1 → 0/0, overlay oculto/básico/detallado/oculto; muestras básico y detallado de 59,853 FPS y RTT 1,979 ms; cierre limpio |
| Color y reconexión | Logs nativos existentes en `windows-cleanup.log` confirman Dual420 antes y después de reconectar; cero presentaciones 4:2:0 y errores |

El árbol Git estaba limpio en el objetivo al iniciar la revisión. Se verificó el SHA-256 del parche de correcciones (`29304c56082374af85315bef50a84ef1fcecb6c8967e360e0da9d06b56ab4fd6`) y su coincidencia con el parche de la compilación Windows temporal más la actualización de README. Los archivos de implementación Windows del bundle local coinciden con Git, normalizando finales de línea. El script de foco recibió posteriormente la adaptación documentada a inspección de menú Win32; los JSON nativos acreditan la ejecución de esa comprobación. Se consultaron los logs `/tmp/po-link-h3-review-native.log`, `/tmp/po-link-h3-review-native-final.log` y los resultados `/tmp/po-link-h3-review-validation/`, en particular `windows-cleanup.log`, los siete JSON de política, `locked-menu.json`, `cleanup.json` y los estados de foco/overlay/reconexión. El archivo `colour.log` está vacío; los datos de color se comprobaron en el log de limpieza que contiene las líneas originales del motor.

Los criterios de T9 (video nativo, legibilidad y medición), T10 (entrada en IDE y terminal), T11 (resize real, formatos, adaptación y mapeo) y T12 (foco local, liberación, overlay y alternancia con juego) cuentan con las evidencias previas de ambos equipos en TASKS.md y los informes T9–T12. Las correcciones no modifican el host ni los parches Linux. La regresión nativa posterior cubre los comportamientos modificados de Windows. Durante esta segunda revisión se volvieron a ejecutar las validaciones del host y se inspeccionaron los artefactos nativos existentes; la sesión gráfica conjunta y las pruebas TLS de integración (41 casos aprobados según la evidencia de correcciones) se evaluaron documentalmente, sin repetirlas.

Limitaciones conservadas: historial Windows compilado desde fuentes temporales, clon Windows aún en `6fb80c9c02131471289d5662d71b82182f373625` según la última comprobación registrada; retiro de la excepción UFW temporal pendiente de confirmación. Snap y rendimiento sostenido a máxima resolución mantienen las validaciones diferidas registradas para T17/T20, al igual que el resto de la aceptación integral V1. La prueba intermitente de portapapeles registrada en Linux pasó aislada y la suite final Windows pasó completa. Distribución e instalación siguen en T19. El alcance de esta aprobación es H3.

## Siguiente acción

El agente puede validar este informe contra el objetivo exacto y registrar el cierre de H3 en TASKS.md con las cuatro tareas T9–T12 completadas. Debe confirmar el retiro de la regla UFW pendiente y gestionar la sincronización Windows con las autorizaciones previstas por AGENTS.md. H4 requiere autorización del usuario para iniciarse. Las validaciones diferidas conservan sus tareas de destino.

No se modificó implementación ni estado de tareas durante esta revisión; se añadió únicamente este informe por solicitud del usuario.

## Prompt para el agente de implementación

```text
Validá el informe docs/h3-review-final.md de la segunda revisión independiente de H3.
Base: 1e964e372f05a8c9695fd18bf7d700896c3700d3
Objetivo revisado: 5919dd3563e1f0791804c9b5f06b0f8425a1f76b
Veredicto: APPROVED.
Contrastá los tres hallazgos resueltos con el código y la evidencia nativa. Comprobá que el árbol operativo corresponde al objetivo revisado y verificá los criterios T9–T12. Si se confirma el informe, registrá H3 como completado en TASKS.md, enlazá la revisión y conservá las validaciones diferidas a sus tareas correspondientes. Confirmá el retiro de la excepción UFW temporal y gestioná la sincronización del clon Windows según AGENTS.md. Informá cualquier bloqueo real y solicitá autorización antes de commit/push o de iniciar H4. No modifiques el informe de revisión.
```
