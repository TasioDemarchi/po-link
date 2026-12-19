# po-link — Plan y seguimiento V1

Todos los hitos y tareas comienzan Pendiente. Estados tareas: Pendiente, En progreso, Completada, Bloqueada. Estados hitos: Pendiente, En progreso, Pendiente de revisión, Requiere correcciones, Completado. Registrar evidencia, fecha, versión de ambos equipos y referencia Git inicial al comenzar cada hito. Completar solo con aceptación y revisión cuando corresponda. Revisiones obligatorias bloquean siguiente hito salvo autorización explícita.

## H1 — Viabilidad técnica
Estado: Pendiente. Base Git: por registrar. Dependencias: ninguna. Fecha límite: siete días desde inicio.
Resultado: prueba de concepto de sesión original con monitor virtual adaptable y evidencia de rendimiento.

| Tarea | Entorno | Dependencia | Aceptación y validación | Estado |
|---|---|---|---|---|
| T1 Inventario y monitor virtual | Linux | — | Registrar versiones GPU/Hyprland; preparar recuperación; crear, cambiar modo y eliminar salida virtual con comandos verificables | Pendiente |
| T2 Traslado y restauración | Linux | T1 | Mover workspaces reales, desactivar panel tras verificar salida virtual, restaurar panel y aplicaciones sin pérdida; probar tapa | Pendiente |
| T3 Transmisión y resize en vivo | Ambos | T2 | Evaluar alternativas Sunshine/Moonlight, Omarchy-Stream u otras; verificar resolución real durante sesión, entradas y nitidez; registrar licencias y decisión de motor | Pendiente |
| T4 Medición y decisión | Ambos | T3 | Medir objetivos SPEC, incluyendo impacto en juego, RTT separado de latencia total; documentar método, límites, dependencias y decisión continuar/replantear | Pendiente |

Aceptación hito: misma sesión, resize real en vivo, recuperación y rendimiento con evidencia. Verificación: demostración nativa y registro reproducible. Si falla o evidencia insuficiente, detener y replantear con usuario. Revisión independiente: Sí. Motivo: arquitectura difícil de revertir; focos: viabilidad real, licencias, captura/encoder, gestión de salida, método de medición y recuperación.

## H2 — Conexión y vinculación segura
Estado: Pendiente. Base Git: por registrar. Dependencia: H1 completado.
Resultado: conexión local autorizada y reproducible.

| Tarea | Entorno | Dependencia | Aceptación y validación | Estado |
|---|---|---|---|---|
| T5 Servicio Linux | Linux | H1 | Servicio de usuario inicia/detiene limpiamente; contrato de conexión versionado y pruebas locales | Pendiente |
| T6 Cliente y descubrimiento | Windows + Linux | T5 | Descubre host en LAN y permite IP manual; pruebas en Ethernet y Wi-Fi | Pendiente |
| T7 Vinculación y autenticación | Ambos | T6 | Consentimiento local, identidad verificada, cifrado de canales, secretos seguros, revocación y rechazo de no autorizados; pruebas negativas | Pendiente |
| T8 Conexión y reconexión | Ambos | T7 | Reconexión autorizada, estados y errores claros, prueba sin WAN y cambio de medio de red | Pendiente |

Aceptación hito: conexión segura sin Internet, sin exposición WAN, revocación efectiva. Verificación: pruebas negativas y flujo completo en ambos equipos. Revisión independiente: Sí. Motivo: acceso remoto sensible; focos: autenticación, cifrado de todos los canales, privilegios, almacenamiento de secretos, bloqueo de sesión y superficie de red.

## H3 — Escritorio remoto interactivo
Estado: Pendiente. Base Git: por registrar. Dependencia: H2 completado.
Resultado: trabajar en Omarchy desde una ventana Windows.

| Tarea | Entorno | Dependencia | Aceptación y validación | Estado |
|---|---|---|---|---|
| T9 Integrar video | Ambos | H2 | Captura y renderizado nativos, texto legible, medición FPS y errores | Pendiente |
| T10 Entradas | Ambos | T9 | Teclado/mouse y coordenadas correctos; pruebas con IDE y terminal | Pendiente |
| T11 Resize | Ambos | T10 | Resolución dinámica real, formatos variados, adaptación y mapeo según SPEC | Pendiente |
| T12 Foco y overlay | Windows + Linux | T11 | Alt+Tab local, liberar entradas al perder foco, overlay oculto/básico/detallado con datos reales; probar alternancia con juego | Pendiente |

Aceptación hito: ventana libre y adaptable, controles seguros, métricas opcionales. Verificación: uso real con IDE y juego, resize repetido y pruebas de foco. Revisión independiente: Sí. Motivo: concurrencia, rendimiento y entradas; focos: captura de teclas, liberación, coordenadas/DPI, resize, recursos y regresiones.

## H4 — Continuidad de sesión
Estado: Pendiente. Base Git: por registrar. Dependencia: H3 completado.
Resultado: uso cotidiano con tapa cerrada y recuperación segura.

| Tarea | Entorno | Dependencia | Aceptación y validación | Estado |
|---|---|---|---|---|
| T13 Automatizar workspaces | Linux | H3 | Guardar estado original, crear virtual antes de desactivar panel; restaurar orden seguro; pruebas con varias ventanas | Pendiente |
| T14 Energía y tapa | Linux | T13 | Inhibir suspensión según política acordada mientras servicio habilitado, restaurar al detener; comprobar tapa y recuperación local | Pendiente |
| T15 Minimización | Ambos | T14 | Reducir/suspender video sin perder sesión, reanudar y medir impacto en FPS local | Pendiente |
| T16 Recuperación | Ambos | T15 | Desconexión, corte LAN, cierre abrupto de cliente/host y reinicio de servicio; recuperar monitor y aplicaciones cuando SO operativo | Pendiente |

Aceptación hito: no perder aplicaciones ni acceso físico por fallos previsibles. Verificación: matriz de fallos, tapa abierta/cerrada y evidencia de restauración. Revisión independiente: Sí. Motivo: estados del sistema y riesgo de escritorio inaccesible; focos: watchdog, orden de restauración, suspensión, permisos, idempotencia y fallos parciales.

## H5 — Interfaz y distribución
Estado: Pendiente. Base Git: por registrar. Dependencia: H4 completado.
Resultado: producto instalable para uso cotidiano.

| Tarea | Entorno | Dependencia | Aceptación y validación | Estado |
|---|---|---|---|---|
| T17 Interfaz final | Windows | H4 | Linear/Kanagawa según SPEC y diseño aprobado; comprobar estados, contraste y ventana nativa | Pendiente |
| T18 Configuración | Windows + Linux | T17 | Dispositivos vinculados, revocación, conexión automática y preferencias de overlay persistentes sin secretos en JSON | Pendiente |
| T19 Instalación | Ambos | T18 | Instalación/desinstalación documentada y limpia; servicio de usuario y cliente reproducibles; restauración de configuración | Pendiente |
| T20 Validación integral | Ambos | T19 | Ejecutar todos los criterios SPEC, registrar resultados, probar uso cotidiano y documentar limitaciones | Pendiente |

Aceptación hito: instalación limpia, flujo completo y criterios SPEC satisfechos. Verificación: checklist integral en hardware real y registro de uso. Revisión independiente: No, si solo integra UI y distribución sin nuevos privilegios ni cambios de seguridad; si aparecen, solicitar revisión obligatoria enfocada en instaladores, permisos y secretos antes del cierre.
