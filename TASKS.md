# po-link — Plan y seguimiento V1

Todos los hitos y tareas comienzan Pendiente. Estados tareas: Pendiente, En progreso, Completada, Bloqueada. Estados hitos: Pendiente, En progreso, Pendiente de revisión, Requiere correcciones, Completado. Registrar evidencia, fecha, versión de ambos equipos y referencia Git inicial al comenzar cada hito. Completar solo con aceptación y revisión cuando corresponda. Revisiones obligatorias bloquean siguiente hito salvo autorización explícita.

Entorno de pruebas, direcciones LAN reservadas y acceso SSH: [docs/entorno-desarrollo.md](docs/entorno-desarrollo.md).

## H1 — Viabilidad técnica
Estado: En progreso. Base Git: `edce110aade5c2bd731f2c561939f024f7bb7aaf`. Dependencias: ninguna. Inicio: 2026-12-19. Fecha límite: 2026-12-26 (siete días desde inicio).
Resultado: prueba de concepto de sesión original con monitor virtual adaptable y evidencia de rendimiento.

| Tarea | Entorno | Dependencia | Aceptación y validación | Estado |
|---|---|---|---|---|
| T1 Inventario y monitor virtual | Linux | — | Registrar versiones GPU/Hyprland; preparar recuperación; crear, cambiar modo y eliminar salida virtual con comandos verificables | Completada |
| T2 Traslado y restauración | Linux | T1 | Mover workspaces reales, desactivar panel tras verificar salida virtual, restaurar panel y aplicaciones sin pérdida; probar tapa | Completada |
| T3 Transmisión y resize en vivo | Ambos | T2 | Evaluar alternativas Sunshine/Moonlight, Omarchy-Stream u otras; verificar resolución real durante sesión, entradas y nitidez; registrar licencias y decisión de motor | Completada |
| T4 Medición y decisión | Ambos | T3 | Medir objetivos SPEC, incluyendo impacto en juego, RTT separado de latencia total; documentar método, límites, dependencias y decisión continuar/replantear | En progreso |

Evidencia T1 (2026-12-19): Omarchy 4.6.1, Hyprland 0.57.2, AMD Krackan2 con amdgpu. Creación, cambio de modo a 1920×1080, 3440×1440 y 1080×1920 a 60 Hz, y eliminación de salida headless mediante temporizador de usuario verificados en la sesión nativa. Panel físico activo con su modo original, tres workspaces ocupados conservados, estado de monitores de Omarchy restaurado y comprobado por hash. `bash -n scripts/h1-t1-monitor.sh` y `bash scripts/h1-t1-monitor.sh` exitosos. Inventario, comandos, evidencia y recuperación en [docs/h1-t1-monitor-virtual.md](docs/h1-t1-monitor-virtual.md). Windows pendiente de inventario en tareas de ambos equipos. Sin bloqueos para T1.

Evidencia T2 (2026-12-19): salida headless a 3440×1440@60 verificada, tres workspaces reales trasladados antes de desactivar eDP-1, panel físico reactivado antes de quitar el virtual y ventanas/PIDs e IDs originales recuperados. La primera recuperación detectó una colisión de IDs por la renumeración de Omarchy; se corrigió y la segunda ejecución completa del temporizador finalizó con código 0. Prueba física de tapa cerrada/abierta con inhibidor temporal superada: logind confirmó ambas transiciones, IPC respondió, salida virtual con DPMS activo y tres ventanas conservadas; recuperación automática finalizó con código 0. Tapa abierta, inhibidor liberado, panel físico y workspaces originales verificados, hashes de configuración y estado iguales a los iniciales. Sintaxis Python y `git diff --check` verificados. Evidencia y procedimiento en [docs/h1-t2-traslado-restauracion.md](docs/h1-t2-traslado-restauracion.md). Sin bloqueos para T2. Siguiente tarea T3 requiere ambos equipos; sincronizar el repositorio en Windows antes de iniciarla.

Evidencia T3 (2026-12-19): Windows 26H2 build 26300.10251, Ryzen 7 7800X3D, RTX 5070 Ti (driver 32.0.16.2147), pantalla 3440×1440@165 Hz; Omarchy 4.6.1, Hyprland 0.57.2, AMD Radeon 840M, Gliff server 0.5.1. Ambos repositorios en `113391c04e580467cab6f6233d61ac107ccae0fb` al comienzo; `git pull --ff-only` autorizado confirmó Windows actualizado. Descargas de gliff-win 0.6.0 y Moonlight PC 6.2.0 con hashes y firmas válidos; SSH con identidad del host verificada. Gliff `gliff-probe protocols`, `gpu` y `roundtrip` pasaron. Salida headless `gliff-1` y video 1584×928, 2984×1028, 884×1228 y retorno a 1584×928 en la misma sesión, GPU→GPU, cero reconexiones/errores de decode, primera imagen 140–166 ms desde envío del resize. Usuario confirmó mouse, teclado y Alt+Tab local. Texto coloreado degradado en Single420; se activó Sharp colour (Dual420, reconstrucción 4:4:4), usuario confirmó nitidez. Cierre limpio SSH y recuperación del panel/workspaces y cinco hashes verificados, tras retirar exclusivamente la entrada temporal del estado Omarchy. Seleccionados Gliff server 0.5.1 + gliff-win 0.6.0 (MIT) con 4:4:4 para medir T4. Sunshine/Moonlight (GPL-3.0) y Omarchy-Stream evaluados documentalmente, sin instalar Sunshine en Linux. Evidencia, fuentes, alcances y procedimiento en [docs/h1-t3-transmision-resize.md](docs/h1-t3-transmision-resize.md). T4 pendiente; rendimiento bajo carga, licencias de dependencias/H.264 y decisión final de H1 aún por verificar. Usuario pidió cerrar la sesión en T3.

Preparación T4 (2026-12-20): ambos clones limpios en `b0e6a0059e3ed12fae84247b7dd4f5ad5e10911d`, acceso SSH permanente operativo, cliente Gliff 0.6.0 disponible y servidor 0.5.1 confirmado. Windows por Ethernet y Omarchy por Wi-Fi; notebook operando con batería durante la consulta. No se iniciaron sesiones de transmisión ni benchmarks. T4 queda pendiente por decisión del usuario, hasta disponer de tiempo para medir FPS e impacto sobre el juego. No hay decisión final de H1.

Evidencia parcial T4: ambos clones sincronizados en `57b57106d779e070e68d4fb3725ee5a31ebb79c2` antes de las mediciones. PresentMon 2.6.1 en Enshrouded 3440×1440, DLSS Calidad sin generación de cuadros, tres intervalos de 60 s por condición: medianas de 82,91 FPS sin Gliff, 83,19 minimizado y 81,99 visible (pérdida 1,11 %, inferior al 5 %). Red mixta Ethernet/Wi-Fi por decisión del usuario: RTT medio 2 ms, sin pérdida ICMP. Tres conexiones vinculadas confirmadas en 1,23–1,33 s; resize real en la misma sesión, envío a primera imagen 138–180 ms. Movimiento a 1584×928 en batería: 56,60 FPS; a 2984×1028: 31,61 FPS en batería y 56,43 FPS con corriente/performance; maximizada a 3392×1384, 18,58 FPS, con reducción adaptativa a 15 FPS. Sin errores de decode. Recuperación del panel, workspaces y cinco hashes verificada, sin servidor Gliff activo. El perfil performance elegido por el usuario se conserva. T4 en progreso: falta cumplir 60 FPS, medir latencia total de interacción y resize desde el gesto, validar objetivos Ethernet y resolver distribución H.264. Gliff sigue como candidato provisional; H1 requiere decisión final y revisión independiente. Método, límites y evidencia en [docs/h1-t4-medicion-decision.md](docs/h1-t4-medicion-decision.md).

Aceptación hito: misma sesión, resize real en vivo, recuperación y rendimiento con evidencia. Verificación: demostración nativa y registro reproducible. Si falla o evidencia insuficiente, detener y replantear con usuario. Revisión independiente: Sí. Motivo: arquitectura difícil de revertir; focos: viabilidad real, licencias, captura/encoder, gestión de salida, método de medición y recuperación.

Investigación T4 (base `fcc5c70acce848f11d2b6fdad633e686d44dce2d`): con corriente/performance y 4:4:4, barrido Wi-Fi de 1584×928 hasta 3392×1384 y retorno. En resolución máxima, 48,90 FPS con cap 60 frente a 29,15 FPS con cap adaptativo de 30. Repetición con trazas: 28,92 FPS maximizada y 28,95 en ventana a igual resolución; encode p50/p95 17,65/20,74 ms, decode medio 7,82 ms, RTT TCP p50 1,83 ms, retransmisiones 0,0045 % en etapa maximizada. El servidor registró la caída a cap 30 con estimación 16,65 Mbps y 52 FPS entregadas; código de Gliff confirma el umbral adaptativo de 17,89 Mbps a esa resolución. El encode por sí solo supera el presupuesto de frame a 60 FPS en esa etapa. Probe local Dual420 3392×1384, encode p50/p95 13,29/16,87 ms, 120/120 frames decodificados. Las dos sesiones conservaron 4:4:4, resolución real y recuperación verificada. El usuario requiere mantener la calidad gráfica. Ethernet conectado con nueva IP 192.168.68.59 y enlace 1 Gbps, SSH pendiente de habilitar en esa dirección desde Windows. Ver [informe de T4](docs/h1-t4-medicion-decision.md). T4 continúa en progreso.

Comparación Ethernet T4: Codex Omarchy habilitó SSH también en `192.168.68.59`, con identidad Ed25519 y restricción Windows verificadas; ambas IP aceptaron la clave y rechazaron acceso sin ella. El stream utilizó la ruta Ethernet de 1 Gbps. A 3392×1384, se midieron 23,42 y 31,49 FPS maximizada con trazas, 20,09 FPS a igual tamaño en ventana y 30,08 FPS maximizada sin trazas. 4:4:4 demostrado en todas las configuraciones, sin errores. RTT ICMP 0,00–0,19 ms medio, cero pérdidas; SSH cifrado independiente 731–769 Mbps. Encode p50 17,53–17,60 ms, p95 17,80–21,04 ms en máximas. Persisten la limitación de codificación y la reducción adaptativa/entrega de frames, aun con Ethernet. Se verificó cierre y recuperación tras ambas sesiones. Documentados los accesos en [entorno](docs/entorno-desarrollo.md) y [SSH](docs/ssh-desarrollo.md) y el método y resultados en el [informe T4](docs/h1-t4-medicion-decision.md). Estado T4 en progreso, faltan 60 FPS, latencia total, resize desde gesto, decisión de motor y revisión independiente. Calidad gráfica 4:4:4 nativa se conserva como requisito indicado por el usuario.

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
Estado: En progreso (adelanto exclusivamente visual de T17). Base Git del adelanto: `b0e6a0059e3ed12fae84247b7dd4f5ad5e10911d`. Dependencia: H4 completado para integrar y cerrar H5.
Resultado: producto instalable para uso cotidiano.

| Tarea | Entorno | Dependencia | Aceptación y validación | Estado |
|---|---|---|---|---|
| T17 Interfaz final | Windows | H4 | Linear/Kanagawa según SPEC y diseño aprobado; comprobar estados, contraste y ventana nativa | En progreso |
| T18 Configuración | Windows + Linux | T17 | Dispositivos vinculados, revocación, conexión automática y preferencias de overlay persistentes sin secretos en JSON | Pendiente |
| T19 Instalación | Ambos | T18 | Instalación/desinstalación documentada y limpia; servicio de usuario y cliente reproducibles; restauración de configuración | Pendiente |
| T20 Validación integral | Ambos | T19 | Ejecutar todos los criterios SPEC, registrar resultados, probar uso cotidiano y documentar limitaciones | Pendiente |

Evidencia parcial T17 (2026-12-20): el usuario autorizó excepcionalmente adelantar solo la interfaz visual desde Windows y confirmó el diseño del proyecto Stitch `12138647453463972417`. Se recuperaron mediante MCP los cinco HTML aprobados y los tokens del sistema de diseño; se conservaron los exportados por el usuario, se renderizaron cinco PNG de referencia (el MCP no entregó recursos individuales de screenshot) y se consolidó [DESIGN.md](DESIGN.md). Implementado prototipo C#/.NET WPF en [apps/windows-client](apps/windows-client/README.md) con inicio, vinculación y estados, configuración y confirmación de revocación simulada, sesión ultrawide/vertical y overlays oculto/básico/detallado, reconexión/error. Diccionario Kanagawa y controles reutilizables, estado y comandos de vista en memoria. Excluidos los selectores de previsualización. SDK .NET 10.0.405 x64 / Desktop Runtime 10.0.16 autorizado para la prueba local, verificado por SHA-512 oficial. Windows 26H2 build 26300.10251. `dotnet restore`, `dotnet build --no-restore` (0 errores, 0 advertencias), `dotnet run --project PoLink.Windows/PoLink.Windows.csproj --no-build` y `dotnet test --no-build` (sin proyecto de tests) ejecutados desde `apps/windows-client`. Prueba de apertura/cierre de 17 escenarios con ventanas responsivas y código 0; inspección interactiva de inicio, configuración, selección de overlay, vinculación manual/espera/resultado, conexión/desconexión simulada, menú y overlays, maximización respetando el área de trabajo y restauración/resize de 1438×682 a 3390×1402 y 541×682 con reorganización de paneles. Contraste calculado de los tokens textuales principales: Fuji White/Sumi Ink 11,26:1, secundario/Sumi Ink 6,66:1, secundario/Wave Blue 5,28:1, texto oscuro/acción 7,23:1, éxito/contenedor 6,37:1 y error/contenedor 4,58:1. Pendientes validación final de DPI, Snap, accesibilidad completa, integración de la lógica y casos reales de SPEC. No se alteraron streaming, contratos ni Omarchy. H1/T4, H2–H4 y sus revisiones independientes conservan las dependencias y estados anteriores. T17 no se da por completada. Sin commit.

Aceptación hito: instalación limpia, flujo completo y criterios SPEC satisfechos. Verificación: checklist integral en hardware real y registro de uso. Revisión independiente: No, si solo integra UI y distribución sin nuevos privilegios ni cambios de seguridad; si aparecen, solicitar revisión obligatoria enfocada en instaladores, permisos y secretos antes del cierre.
