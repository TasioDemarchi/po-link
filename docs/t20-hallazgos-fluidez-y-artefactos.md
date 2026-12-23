# T20 — Informe de hallazgos sobre fluidez y artefactos intermitentes

**Fecha:** 2026-12-21. **Estado:** investigación de la incidencia en curso. **Base Git:** `3eb338feb5661fac691ac53fb98bdd3233b1faad` con las modificaciones T20 en el working tree.

## Resumen

Durante el uso cotidiano después de instalar el refresh IDR periódico, la cadencia continua y la recuperación adaptativa, el usuario informó dos síntomas. Volvieron a aparecer algunos artefactos visuales que desaparecieron rápidamente. En otro momento, el HUD indicaba aproximadamente 57 FPS, pero el movimiento se percibía como si tuviera unos 25 FPS.

La sesión registró una pausa máxima de 164 ms entre presentaciones y un tiempo máximo de decodificación de 115,53 ms. Esto confirma que existieron interrupciones puntuales aunque el promedio de FPS seguía siendo elevado. También se confirmó mediante código que el HUD contabiliza las presentaciones de cuadros recodificados a partir de la misma captura. Por consiguiente, el FPS presentado puede ser mayor que la frecuencia real a la que llegan imágenes nuevas del escritorio.

Las mediciones posteriores de PresentMon y del cliente mostraron una cadencia cercana a 60 FPS y ninguna pausa de la misma magnitud. El incidente perceptual no coincidió con esa ventana de medición y su causa concreta permanece abierta. La desaparición rápida de los artefactos es coherente con la estrategia de refresh periódico, sin demostrar que esta haya sido el mecanismo de recuperación en ese episodio.

**Prioridad técnica:** medir la disponibilidad de capturas nuevas, la antigüedad de los cuadros y los intervalos de presentación por cuadro antes de ajustar nuevamente la cadencia o la calidad. Mantener resolución nativa y color 4:4:4.

## 1. Contexto de la sesión

| Parámetro | Valor observado |
|---|---|
| Host | Omarchy, Hyprland 0.57.2, Radeon 840M |
| Cliente | Windows, RTX 5070 Ti, renderer T20 con correcciones de foco |
| Motor Linux | Gliff 0.5.1, parches T9–T15 y tres parches de calidad T20 |
| SHA-256 del motor instalado | `145afc02a7510de05fa2abfcb69d9159cc968cdf4987e8ef2abbbbe380ad4a81` |
| Red | Notebook Wi-Fi, Windows Ethernet, sesión TCP/TLS |
| Resolución de stream y vista | 1690×1370, escala de Omarchy 1,25 |
| Cadencia seleccionada | 60 FPS; monitor virtual a 60 Hz |
| Pantalla Windows | 3440×1440, 165 Hz |
| Presentación | DXGI flip-discard, 2 buffers, sync interval 1, latencia máxima de cola 1 |

El tamaño utilizado por el usuario tiene aproximadamente un 79 % más de píxeles que el objetivo sintético de 1440×900 empleado para comprobar las tres correcciones. Por ello, los buenos resultados de la prueba sintética anterior no representan por sí solos las mismas condiciones de captura y encode. Ver [validación original](t20-calidad-video.md).

## 2. Evidencia observada

### 2.1 Contadores acumulados durante la sesión

Tras el aviso del usuario, la primera consulta encontró 15.151 cuadros recibidos y confirmados, 76 descartes de slot y cero errores de decode o drain. La etapa de ventana activa registraba 75 descartes, una pausa máxima de 164 ms y una latencia local de presentación p95 de 0,4 ms. El decoder registraba p50 de 0,4 ms, p95 de 0,5 ms y máximo de 115,53 ms. No se observó pérdida de dispositivo. GPU Windows 3 % y decoder 4 % en esa consulta.

Un descarte de slot corresponde a una imagen decodificada que fue sustituida antes de presentarse, de acuerdo con el modelo de entrega del cuadro más reciente. Los 76 descartes representan aproximadamente 0,50 % de los cuadros recibidos en ese momento. Son acumulados, carecen de un timestamp individual en la estadística disponible y pueden haberse agrupado en ráfagas. La pausa de 164 ms equivale aproximadamente a diez intervalos de 60 FPS. El máximo de decode equivale a siete intervalos, pero ambos máximos son independientes: la evidencia no permite afirmar que ocurrieron simultáneamente o durante el episodio reportado.

Una consulta posterior, con la misma sesión aún activa (~6 min 35 s de duración), registró 23.611 cuadros recibidos, los mismos 76 descartes, los mismos máximos y cero errores. No hubo aumento de descartes en ese intervalo observado. En la última muestra, el HUD indicó 59,86 FPS, RTT de protocolo 3,29 ms, decode medio 0,46 ms, video de 12,06 Mbps y GPU/decoder Windows 5 %/5 %.

### 2.2 Muestreo durante 30 segundos

Se recogieron 30 muestras del JSON de estadísticas entre 23:46:11 y 23:46:41 ART (02:46:11–02:46:41 UTC del día siguiente), mediante SSH con identidad fijada y sin intervenir en la sesión.

| Métrica | Mínimo | Mediana | Máximo |
|---|---:|---:|---:|
| FPS presentados | 59,83 | 59,93 | 60,25 |
| FPS decodificados | 59,83 | 59,93 | 60,25 |
| RTT de protocolo (ms) | 5,22 | 6,82 | 9,41 |
| Bitrate de video (Mbps) | 2,64 | 3,30 | 5,18 |
| Decode medio de cada muestra (ms) | 0,36 | 0,37 | 0,39 |
| Cap reportado | 60 | 60 | 60 |

Los contadores de cuadros pasaron de 16.111 a 17.913 y el contador de descartes quedó en 76. El máximo de pausa se mantuvo en 164 ms y el máximo de decode en 115,53 ms. El problema no se reprodujo en esa ventana. Las muestras periódicas pueden repetir el mismo valor publicado por el cliente si se consulta antes de su actualización; se conservó el contador acumulado como corroboración.

### 2.3 Regularidad visible en Windows (PresentMon)

Se utilizó PresentMon 2.6.1 ya disponible, con SHA-256 verificado contra el registrado en H4 (`809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a`). Se filtró por PID del proceso renderer nativo durante 20 s. El CSV contiene 1.210 presentaciones de una sola swap chain, modo `Hardware Composed: Independent Flip`, cero descartes ETW. En 19 intervalos completos de un segundo se contabilizaron 60–61 presentaciones.

| Intervalo (ms) | P50 | P95 | P99 | Máximo |
|---|---:|---:|---:|---:|
| Entre llamadas Present | 16,78 | 18,93 | 20,27 | 31,40 |
| Entre cambios mostrados (ETW) | 18,18 | 18,22 | 24,24 | 30,32 |
| Hasta mostrarse desde Present | 3,96 | 6,63 | 6,96 | 7,11 |
| Tiempo dentro de Present | 0,068 | 0,088 | 0,136 | 2,81 |

Ningún intervalo de presentación o cambio mostrado superó 33,3 ms en esta captura posterior. No obstante, una serie a 60 FPS se distribuye sobre una salida Windows de 165 Hz, cuyo período es ~6,06 ms. Al agrupar `msBetweenDisplayChange` por cantidad aproximada de refrescos se observaron 20 intervalos de un refresco, 313 de dos, 859 de tres, 16 de cuatro y 2 de cinco. Por ello existe una variación normal de 12–18 ms en buena parte de la secuencia y algunos intervalos de 24–30 ms. Esto puede contribuir a una percepción de menor uniformidad; no explica por sí solo una sensación sostenida de 25 FPS ni demuestra que la pantalla sea la causa de la incidencia.

PresentMon mide la presentación y el cambio de imagen según ETW/DXGI, sin inspeccionar el contenido de píxeles ni comprobar si la captura remota es nueva. Estas métricas y el RTT son distintos de la latencia total de interacción del usuario.

## 3. Hallazgos de código

### H1 — El HUD no mide la frecuencia de capturas nuevas

**Confirmación: alta, por implementación. Impacto: alto en el diagnóstico.**

El [parche de overlay](../apps/video-engine/patches/gliff-win-v0.6.0-overlay.patch) calcula `presented_fps` con la diferencia del contador de imágenes presentadas dividida por el tiempo de muestreo. El [parche de cadencia continua](../apps/video-engine/patches/gliff-v0.5.1-t20-constant-fps.patch) permite recodificar `last_frame` cuando no existe un `pending` nuevo y el reloj de pacing permite transmitir. Cada transmisión recibe un nuevo `frame_id`, aunque provenga del mismo buffer capturado. A continuación, el cliente la decodifica, la ofrece al slot y puede presentarla como un fotograma más.

Ejemplo ilustrativo: 25 capturas nuevas más 32 repeticiones por segundo producen 57 presentaciones. El HUD puede mostrar 57 FPS mientras la animación real tiene hasta 25 actualizaciones nuevas por segundo. Esta combinación concreta no se midió en la incidencia. Los duplicados son una optimización válida durante la inactividad y pueden refinar la imagen; pasar a movimiento exige comprobar cuánto tiempo demora en llegar cada captura nueva.

El tipo `CapturedFrame` del motor Linux ya expone `sequence` y `presentation_ns` del compositor. El protocolo VideoFrame v1 transmite `frame_id`, `pts_us`, `keyframe` y las cargas H.264 de ambos flujos, pero la sesión asigna `pts_us` al enviar y omite la secuencia de captura. `damage` se informa como rectángulo completo del stream. Con la telemetría actual no se puede reconstruir la distinción de manera fiable a partir de Windows solamente. Es posible instrumentar logs locales correlacionados mediante `frame_id` sin cambiar el protocolo para una investigación inicial.

### H2 — Posible limitación de captura y serialización con encode

**Confirmación: arquitectura comprobada; impacto durante la incidencia no medido.**

En `gliff-server/src/session.rs`, `pump_encoder()` consume `pending` o repite `last_frame`, ejecuta `encode_and_send()` de forma síncrona y pide la siguiente captura al terminar cuando no existe una solicitud pendiente. El hilo Wayland de captura es independiente, pero el procesamiento del evento de captura comparte el bucle de sesión con la codificación. En movimiento sostenido, un encode lento puede retrasar la siguiente solicitud o impedir que un cuadro nuevo se procese antes de una ranura de pacing. Los cuadros reemplazados en `pending` mantienen baja latencia, aunque reducen las capturas únicas enviadas.

La [investigación H1](h1-t4-optimizacion-gliff.md) ya ensayó solapar captura y encode y observó una mejora moderada aislada en su carga de prueba. En la sesión presente, la carga aumentó con respecto a 1440×900 y las repeticiones continuas agregan trabajo. Hace falta medir la cadencia de captura y el tiempo entre solicitud y entrega, las capturas reemplazadas, y el porcentaje de ranuras ocupadas con repeticiones antes de decidir si conviene solapar más las etapas. Se debe conservar el anillo DMA-BUF y la vida de los buffers para evitar lecturas de superficies recicladas.

### H3 — Picos de latencia y sustitución de cuadros confirmados

**Confirmación: contadores observados; etapa causante sin determinar.**

La pausa de 164 ms, el máximo de decode de 115,53 ms y los 76 descartes justifican instrumentar latencia por cuadro y percentiles de intervalos, además del promedio de FPS. Los resultados posteriores muestran que el renderer puede mantener la cadencia en condiciones normales, y que la GPU Windows tenía margen en las consultas puntuales. No se puede deducir que la GPU jamás se saturó durante el episodio ni que los tres indicadores tengan un origen común. La pérdida o retransmisión en TCP también puede aplazar datos válidos en orden, sin producir errores de decodificación; no hubo cola de envío sostenida en las consultas y no hay correlación temporal histórica para atribuir el defecto a la red Wi-Fi.

### H4 — Renovación visual periódica como mitigación

**Confirmación: mecanismo probado; persistencia del defecto reportada.**

El [parche de refresh](../apps/video-engine/patches/gliff-v0.5.1-t20-keyframe-refresh.patch) fuerza IDR aproximadamente cada 3 s mientras haya capacidad de envío. Las pruebas anteriores comprobaron intervalos de 3,033–3,039 s. Un IDR reconstruye la referencia de los flujos H.264 desde una imagen independiente. El usuario confirmó que los artefactos ahora desaparecieron rápidamente. La causa del defecto aún puede estar en la captura, la sincronización GPU/VA-API, los flujos Dual420 o el decoder/composición en Windows. Cero errores de decode no excluye un cuadro visualmente incorrecto. También interesa determinar si el IDR, al ser normalmente mayor que un P-frame, coincide con la degradación de fluidez; no existe aún evidencia de esa correlación.

### H5 — Diferencia entre 60 Hz de origen y 165 Hz de destino

**Confirmación: cuantización observable; prioridad secundaria.**

El monitor virtual opera a 60 Hz y el monitor Windows a 165 Hz. PresentMon confirmó la alternancia visible de períodos que se esperan de esas frecuencias. Una prueba A/B autorizada a 120 Hz (dos refrescos por cuadro de 60 FPS) o 60 Hz permitiría cuantificar la influencia del pacing visible. La muestra actual no permite adjudicar la degradación al refresco del panel. No se modificó la frecuencia de Windows ni se seleccionó otra calidad de video.

## 4. Plan de diagnóstico y criterios de verificación

1. **Separar capturas nuevas y repeticiones en instrumentación del host.** Contabilizar capturas recibidas, capturas reemplazadas en `pending`, cuadros nuevos enviados, cuadros repetidos enviados y edad del buffer al iniciar encode. Correlacionar cada cuadro por `frame_id`, `capture.sequence`, indicador de IDR y tiempos monotónicos locales. Recoger tiempos de espera de captura, split/encode, tamaño de main/aux, cap, bytes en vuelo, tiempo de writer y ACK. Se puede usar un muestreo agregado y un log acotado cuando se detecte un gap, sin registrar contenido del escritorio, credenciales ni entradas del usuario.
2. **Instrumentar la ruta cliente.** Correlacionar `frame_id` recibido con inicio/fin decode, publicación en slot, sustitución y presentación; medir p50/p95/p99/máximo y número de pausas por encima de 33,3, 50 y 100 ms en modo 60 FPS. En una siguiente iteración, incorporar contadores de capturas nuevas y repeticiones al overlay detallado mediante un mecanismo versionado compatible, si se aprueba. Las diferencias de relojes entre máquinas se evitan correlacionando por identificador y analizando duraciones locales; la edad extremo a extremo exigirá un método de sincronización o la prueba de entrada a píxel ya prevista en SPEC.
3. **Reproducir el problema en condiciones representativas.** Ensayar 1690×1370, escala 1,25 y 30/60 FPS, con escritorios estáticos, escritura, scroll y movimiento continuo, además de ChatGPT Desktop durante uso supervisado. Usar un objetivo sintético con contador visual único por actualización y color conocido para distinguir capturas nuevas de repeticiones y evaluar artefactos sin grabar contenido personal. Registrar al menos 180 s por condición y extender una sesión a 30–60 min para intentar reproducir la degradación progresiva. Comparar Wi-Fi/Ethernet y verificar si los picos coinciden con IDR, resize, aplicación o periodos de actividad.
4. **Aplicar y medir una corrección por vez según los datos.** Si la tasa de capturas nuevas cae mientras se mantiene el FPS presentado, priorizar una solicitud de captura adelantada y manejo de `pending` antes del repeat, manteniendo las cotas de cola e integridad DMA-BUF. Si los gaps se concentran en IDR, estudiar el intervalo, tamaño, presupuesto y captura/encode durante el refresh con ambos flujos sincronizados. Si aparecen en decode/present, estudiar los tiempos y descartes del renderer y el refresco de destino. Si los artefactos se reproducen, comparar una captura sintética de referencia del compositor con la imagen decodificada para localizar la primera etapa donde difieren.

Criterios de aceptación siguen siendo los [requisitos V1](../SPEC.md): mínimo de 30 FPS estables en movimiento, objetivo 60 FPS, resolución nativa y Dual420. En la prueba específica de recuperación se deben comparar frecuencia de capturas nuevas (bajo contenido que cambia), antigüedad del cuadro, regularidad visible, latencia de interacción, carga y bitrate. Durante contenido estático puede existir una frecuencia baja de capturas nuevas por diseño, manteniendo la imagen estable. Para evaluar visualmente la incidencia se debe informar la duración de artefactos y recurrencia, incluso si se recupera sin reconectar. No se considera cumplido el objetivo de latencia ni el de ausencia de artefactos con los promedios de FPS observados.

## 5. Evidencias y estado

- Mediciones privadas Windows: `D:\dev\po-link-t20-video-quality-evidence\live-renderer-present.csv` (PresentMon, 1.210 filas) y estadísticas temporales de la sesión.
- Muestreo privado Linux: `/tmp/po-link-t20-video-evidence/live-degradation.jsonl` (30 filas); fuente reconstruida `/tmp/po-link-t20-video-quality` con los tres parches T20. Los datos remotos se consultaron mediante OpenSSH con host key fijada y sin exportar credenciales ni contenido de pantalla.
- [Validación de las correcciones T20](t20-calidad-video.md), [investigación de rendimiento H1](h1-t4-optimizacion-gliff.md) y [seguimiento general](../TASKS.md).

Se conservó la sesión original y la configuración de los dos equipos durante la investigación. El alcance de este trabajo es el informe de diagnóstico. T20 continúa abierto por reproducción y corrección del origen de los artefactos y de las degradaciones intermitentes.

## 6. Diagnóstico controlado ejecutado (21–22 de diciembre de 2026)

El usuario autorizó el cierre temporal y las pruebas en el mismo tamaño. Se preparó recuperación independiente antes de cerrar la conexión y se comprobó restauración del panel físico. Se construyeron dos motores experimentales desde el árbol Gliff aprobado, sin modificar la instalación habitual ni el renderer Windows:

- [Instrumentación de captura](experiments/gliff-v0.5.1-t20-capture-diagnostics.patch), SHA-256 del binario `5ec5a64dcd4575b6a5b9066efe89c8ebd9674ac787d53527bbfdd043bc7657b6`. Registra solicitudes, capturas recibidas/reemplazadas, secuencia Wayland, timestamp de presentación del compositor, edad al comenzar encode con CLOCK_MONOTONIC, repetición, IDR, tamaño, tiempo de encode, retraso respecto al pace, writer y ACK por `frame_id`. No registra píxeles ni entradas del usuario. Eventos de sesión y writer en trazas locales; se usaron las estadísticas del renderer existente y PresentMon en Windows. El diagnóstico no ha incorporado aún un contador por `frame_id` de recepción, decode y presentación en el cliente.
- [Experimento de solicitud anticipada de captura](experiments/gliff-v0.5.1-t20-capture-overlap-experiment.patch), SHA-256 del binario `e0e4e180dc2d1a61b599216225d8bdcd6247533758baa4ddadbda904c0e288ad`. Solicita una captura antes de codificar un cuadro nuevo si no existe solicitud pendiente, conservando el anillo DMA-BUF y la política latest-wins. Es una variante de diagnóstico para comprobar H2, sin adopción productiva.

Con Rust/Cargo 1.100.1, `cargo fmt --all`, `cargo test --offline --locked --release -p gliff-server` (53 PASS por build), `cargo build --offline --locked --release -p gliff-server` y comprobación de aplicabilidad de parches PASS. Ambos motores se seleccionaron temporalmente por drop-in de systemd, con respaldo del motor instalado intacto.

### 6.1 Método

Dos sesiones reales autenticadas con WPF en Windows, Wi-Fi→Ethernet, 1690×1370 a escala 1,25, 60 FPS y ambos flujos Dual420. Objetivo GTK fullscreen en el monitor virtual con texto sintético, franjas de movimiento y cinco barras RGB/blanco/negro de referencia. La secuencia tiene 15 s iniciales estáticos, 60 s de movimiento continuo, 30 s de escritura simulada (10 actualizaciones/s), 60 s de movimiento y 15 s estáticos finales. El objetivo registra su reloj de dibujo y transiciones de fase. Se recortan dos segundos en cada extremo para el resumen de fases. Se toman 180 muestras Windows por conexión, separadas aproximadamente un segundo. PresentMon registra 30 s por conexión; sus intervalos no aportan timestamp común exacto con el log por cuadro del servidor. Se muestrean cinco puntos de color de referencia por segundo solamente cuando están dentro de la ventana renderer. Esto detecta alteraciones grandes en esos puntos, sin detectar necesariamente líneas finas o errores en otras regiones.

El primer ensayo emitió eventos en journald. Se constató supresión de mensajes por rate limit de systemd (130 y 1.101 mensajes); faltan 383 eventos `frame encoded` acumulados al comparar los `frame_id` extremos. En particular faltan 18 registros dentro del núcleo de movimiento 2, y el comienzo del tramo estático final tiene un hueco de registros. No se interpreta un salto de identificador como pausa real: se calculan gaps de salida solamente entre identificadores consecutivos registrados. Se omite el FPS fresco exacto del último tramo estático. Para el segundo ensayo se redirigió el stderr del servicio a un archivo privado temporal y se verificará continuidad de identificadores antes de comparar. No se alteró el rate limit global.

### 6.2 Motor actual instrumentado

| Fase | Dibujos GTK/s | FPS enviados | Capturas nuevas enviadas/s | Repetición |
|---|---:|---:|---:|---:|
| Estático inicial | 0,00 | 60,00 | 0,27 | 99,55 % |
| Movimiento 1 | 60,00 | 59,99 | 59,99 | 0,00 % |
| Escritura simulada | 9,99 | 60,00 | 10,00 | 83,33 % |
| Movimiento 2 | 60,00 | 59,99 (IDs) | ≥59,67 (registros) | 0,00 % de los registrados |
| Estático final | 0,00 | HUD mediano 59,89 | Indeterminado, logs incompletos | 99,75 % de los registrados |

La prueba confirma H1 directamente: cuando el objetivo produce 10 cambios/s se enviaron 10 capturas nuevas/s y aproximadamente 50 repeticiones/s, manteniendo el HUD próximo a 60. En movimiento continuo el servidor capturó y transmitió prácticamente todos los cambios. No se reprodujo una caída sostenida de capturas nuevas bajo movimiento a 60 Hz; la percepción reportada podría obedecer a una fuente de contenido más lenta o a otro atasco intermitente. El trazo de ventana inicial de la sesión real y el promedio de FPS por sí solos no permiten resolver esa alternativa.

| Fase | Edad de captura nueva al empezar encode P50/P95 (ms) | Encode P50/P95 (ms) | Gap de envío P95/máx (ms) | ACK después de encode P95/máx (ms) |
|---|---:|---:|---:|---:|
| Movimiento 1 | 17,51/18,27 | 7,11/8,25 | 17,58/23,74 | 4,70/20,41 |
| Escritura | 8,83/16,88 | 6,22/7,38 | 18,37/23,59 | 4,59/33,30 |
| Movimiento 2 (registros presentes) | 10,50/11,22 | 6,13/6,84 | 18,12/22,46 | 5,61/58,84 |

En estático inicial se observaron ACK tardíos (P95 100,46 ms y máximo 156,77 ms después de encode), aun con writer P95 0,14 ms, RTT de protocolo P95 de 3,17 ms y gaps de envío máximos 21,38 ms. El cliente registró un pico de decode de 40,97 ms y un descarte de slot en toda la prueba; con la telemetría actual no se puede atribuir el retraso de ACK al puente TLS, el decoder, el redireccionamiento de pipes, la red o el scheduling. La demora del ACK no demuestra una demora idéntica de presentación. El lector del cliente contabilizó 10.909 cuadros confirmados y cero errores decode/drain, cero solicitudes de keyframe al final de las muestras.

En movimiento 1 el IDR tuvo encode mediano/p95 7,12/7,89 ms frente a encode de todos los cuadros de 7,11/8,25 ms, y tamaño mediano 26,75 KB frente a 16,66 KB para cuadros P. El ACK p95 de IDR fue 4,48 ms frente a 4,70 ms de todos los cuadros. En estas condiciones el refresh no provocó una pausa sostenida de emisión. En PresentMon (1.819 filas, 30 s posteriores de la misma prueba), el gap de presentación P50/P95/P99/máximo fue 16,83/18,80/20,29/71,22 ms, tres muestras >33,3 ms y dos >50 ms; cero descartes ETW. Esto confirma que la regularidad visible puede sufrir interrupciones puntuales con un FPS promedio elevado. No se dispone de correlación exacta por ID de cuadro entre esos gaps y las trazas del host, por lo que su causa sigue pendiente.

172 muestras de cinco colores sintéticos durante la sesión, con error absoluto máximo por canal de 1 sobre 255. No se detectó una desviación en esos puntos; el resto de la imagen y los artefactos finos quedan fuera de ese método de muestreo.

### 6.3 Experimento de captura anticipada

El segundo registro tiene 10.981 cuadros codificados consecutivos (IDs 0–10.980), sin pérdidas de registro. Solicitud anticipada 83 veces, solicitud normal 7.663 veces. Aproximadamente el 1,07 % de las solicitudes instrumentadas siguió la rama adelantada: en la mayoría de las ocasiones el motor ya mantenía una solicitud de captura en vuelo antes del siguiente encode.

| Fase | Dibujos GTK/s | FPS enviados | Capturas nuevas enviadas/s | Repetición |
|---|---:|---:|---:|---:|
| Estático inicial | 0,00 | 60,00 | 0,27 | 99,55 % |
| Movimiento 1 | 60,00 | 59,99 | 59,99 | 0,00 % |
| Escritura simulada | 10,02 | 59,99 | 11,38 | 81,03 % |
| Movimiento 2 | 60,00 | 60,01 | 59,90 | 0,18 % |
| Estático final | 0,00 | 60,00 | 0,09 | 99,85 % |

Una captura con nueva secuencia puede incluir los mismos píxeles que la anterior, por ejemplo al producirse eventos del compositor sin un dibujo nuevo. La frecuencia de capturas nuevas es una cota de oportunidades de actualización del contenido, no una comprobación de píxeles únicos. La escritura simulada de la variante muestra 11,38 capturas/s para 10,02 dibujos/s, un ejemplo de esta distinción.

| Fase | Edad de captura nueva al empezar encode P50/P95 (ms) | Encode P50/P95 (ms) | Gap de envío P95/máx (ms) | ACK después de encode P95/máx (ms) |
|---|---:|---:|---:|---:|
| Movimiento 1 | 16,90/17,65 | 10,48/10,96 | 19,01/21,35 | 5,25/34,46 |
| Escritura | 9,65/17,30 | 8,99/9,28 | 17,83/19,82 | 66,74/149,39 |
| Movimiento 2 | 4,21/4,46 | 9,74/10,53 | 18,85/25,99 | 5,24/34,39 |

El experimento no incrementó la cadencia de capturas en movimiento continuo porque ambas variantes ya operaban cerca de 60. La edad de la captura bajó en el segundo tramo de movimiento (mediana 10,50→4,21 ms), pero el encode aumentó allí (6,13→9,74 ms) y también en el primer tramo. La fase relativa del capturador y del pacing, las variaciones de ejecución y el distinto destino de logging impiden atribuir esa diferencia a la solicitud adelantada exclusivamente. No se adoptó la variante experimental. Queda una posibilidad de optimización cuando se logre reproducir la caída de capturas nuevas en movimiento real.

La demora de ACK volvió a aparecer, ahora durante escritura simulada: máximo 149,39 ms, P95 66,74 ms, sin un gap de emisión superior a 19,82 ms en esa fase. Se confirma su intermitencia y la necesidad de instrumentar el camino del cliente antes de atribuirla a la red o al decoder. El cliente registró seis descartes de slot y un máximo de decode de 34,20 ms en 10.895 cuadros confirmados, sin errores de decode/drain. PresentMon, 1.817 filas durante una muestra de movimiento, registró gap P50/P95/P99/máx 16,83/19,00/20,41/38,97 ms entre presentaciones, una muestra >33,3 ms, ninguna >50 ms y cero descartes ETW. Las capturas ETW de ambos ensayos cubren ventanas diferentes de 30 s, por lo que no demuestran una reducción causal de los gaps al modificar la solicitud. Los cinco puntos de color muestreados en 172 instantes volvieron a tener error máximo por canal de 1 sobre 255, sin artefactos detectados en esos puntos.

### 6.4 Conclusiones actualizadas y siguiente sesión de diagnóstico

1. **Confirmado:** la cadencia continua mantiene ~60 FPS de envío/presentación incluso con 10 capturas nuevas/s en escritura simulada, o casi ninguna cuando la imagen estática se estabiliza. Contar capturas nuevas y cuadros presentados por separado es la próxima mejora diagnóstica del HUD; para cuadros visualmente distintos se necesita además un marcador o comparación de contenido en una prueba sintética.
2. **Confirmado:** pueden existir pausas visibles relevantes con buen FPS promedio (71,22 ms entre presentaciones en una prueba controlada; 164 ms en los contadores históricos de usuario) y ACK que se retrasan 149–157 ms aunque el servidor mantenga su ritmo. Los máximos no están correlacionados por ID de cuadro con la presentación. Requiere instrumentar el renderer y el puente en Windows como se especifica en el punto 4 del informe, además de extender captura ETW durante la incidencia.
3. **Hipótesis de cuello de botella de captura delimitada:** el contenido sintético a 60 Hz y 1690×1370 produjo ~60 capturas nuevas/s de manera sostenida en las dos variantes. Adelantar la solicitud tuvo poca incidencia en el flujo y no aportó una mejora consistente. La hipótesis de una limitación específica durante ChatGPT Desktop permanece pendiente de observación real.
4. **Artefactos:** la mitigación periódica se conserva. No se reprodujeron artefactos en las referencias de color inspeccionadas, ni una caída sostenida equivalente a la sensación de 25 FPS en movimiento continuo. Se conserva pendiente localizar la primera etapa de la imagen donde aparece la corrupción, mediante prueba visual sintética de mayor cobertura y sesión de uso real. No hay fundamento para cambiar codec, calidad, LAN o refresh IDR por los resultados de hoy.

Las dos pruebas se cerraron normalmente, el panel eDP-1 2880×1800 escala 2 fue restaurado y el watchdog quedó inactivo. Se retiraron el drop-in de diagnóstico, los temporizadores independientes, las tareas temporales Windows y los objetivos sintéticos. Se verificó manifiesto de instalación Linux, identidad cifrada con hash previo y motor habitual SHA-256 `145afc02a7510de05fa2abfcb69d9159cc968cdf4987e8ef2abbbbe380ad4a81`. Las preferencias de FPS, el vínculo y los binarios Windows se conservaron. El host está activo, el cliente habitual se abrió listo para conectar y los binarios diagnósticos permanecen fuera de la instalación.

Se guardaron las trazas y resultados fuera de Git en `/home/tachi/.local/state/po-link-t20-diagnostic.gw9jCq` (directorios `baseline` y `overlap`, archivos `summary.json`, logs, CSV, scripts y binarios experimentales) para conservar la evidencia tras reiniciar. Windows conserva la evidencia privada en `D:\dev\po-link-t20-diagnostic-evidence`. Los parches diagnósticos están en `docs/experiments` y se pueden aplicar sobre el árbol Linux T20 final; no forman parte de la instalación productiva.

El usuario pidió terminar las pruebas controladas y retomar en la próxima sesión. Pendientes acordados: sesión instrumentada durante uso de ChatGPT Desktop para identificar el episodio real, instrumentación por frame_id del cliente Windows, comparación posterior en 30 FPS y Ethernet si resulta pertinente. T20 sigue abierto y no se iniciaron nuevas correcciones productivas. Sin commit/push.

## 7. Diagnóstico por cuadro del renderer y comparación de red (22 de diciembre de 2026)

El usuario autorizó continuar, cerrar temporalmente la conexión y utilizar una versión diagnóstica de Windows. Se mantuvo el motor habitual instalado y se utilizaron binarios experimentales fuera de la instalación. Se reutilizó el servidor instrumentado de la sección 6 y se construyó el [parche diagnóstico Windows](experiments/gliff-win-t20-renderer-diagnostics.patch). Registra el tiempo monotónico del encabezado recibido, lectura completa de cargas, entrada/ejecución del decoder, retorno al hilo de sesión, ACK encolado/escrito, slot publicado/sustituido y comienzo/fin de Present, junto al `frame_id`. El log CSV opt-in se abre en archivo separado con buffer y sin contenido de pantalla ni entradas. La correlación host/cliente usa IDs de cuadro y resta duraciones locales; no supone que los relojes de ambos equipos estén sincronizados.

Windows nativo Rust 1.99.1, build Release y pruebas Cargo PASS (1346 pruebas biblioteca y 35 de integración). `cargo fmt --all` y `--check` con el rustfmt 1.98.1 ya instalado PASS; el toolchain fijado 1.99.1 no tiene rustfmt ni Clippy, y no se instalaron componentes adicionales (Clippy pendiente). Se verificó que el parche sobre los seis archivos fuente normalizados reproduce las fuentes compiladas. Renderer diagnóstico SHA-256 `1ac72c28d92c901787e453ec7d42930054369eb30b436f868eada1bcab510b32`, servidor diagnóstico SHA-256 `5ec5a64dcd4575b6a5b9066efe89c8ebd9674ac787d53527bbfdd043bc7657b6`.

### 7.1 Uso real por Wi-Fi y Ethernet

Dos sesiones de 180 s registradas en el mismo tamaño 1690×1370, escala 1,25, 60 FPS, cliente WPF autenticado y monitor Windows 165 Hz. El usuario utilizó sus aplicaciones. Para Ethernet conectó físicamente el cable de la notebook; se confirmó enlace negociado 1000 Mbit/s, IP local de video `.59` y ruta hacia Windows por `enp195s0`; por Wi-Fi se verificó `.58` y `wlp194s0`. Se excluyen los cuadros anteriores a la marca de inicio de uso para el análisis correlacionado. PresentMon muestreó ~170 s por conexión. Las cargas fueron de uso real y diferentes, por eso no se consideran una comparación de bitrate con estímulo idéntico.

| Métrica | Wi-Fi | Ethernet |
|---|---:|---:|
| Cuadros correlacionados | 9.439 | 10.801 |
| HUD FPS mediano | 59,88 | 59,98 |
| RTT del protocolo mediano (ms) | 4,59 | 2,29 |
| Bitrate de video mediano (Mbps) | 13,46 | 4,83 |
| Lectura de payload máxima (ms) | 102,19 | 6,19 |
| Decode p95 / máximo (ms) | 0,47 / 11,90 | 0,38 / 5,40 |
| Espera en slot p95 / máximo (ms) | 0,043 / 5,76 | 0,096 / 15,48 |
| Duración llamada Present p95 / máximo (ms) | 1,79 / 6,12 | 0,084 / 8,45 |
| Encode→ACK host p95 / máximo (ms) | 18,16 / 154,31 | 2,32 / 15,80 |
| Residuo transporte/pipes p95 / máximo (ms) | 16,66 / 153,84 | 1,86 / 15,28 |
| Gap de presentación correlacionada p99 / máximo (ms) | 36,72 / 167,30 | 20,39 / 63,21 |
| Gaps > 33,3 / 50 / 100 ms (correlación) | 104 / 57 / 38 | 2 / 1 / 0 |
| Gaps > 33,3 / 50 / 100 ms (PresentMon) | 120 / 52 / 26 | 2 / 1 / 0 |
| Errores decode/drain | 0 / 0 | 0 / 0 |

El residuo transporte/pipes es el intervalo de host desde encode hasta recepción de ACK menos el intervalo de Windows desde recepción de encabezado hasta escritura del ACK. Incluye ambas direcciones, colas y relays, y no equivale a latencia de red unidireccional. Los máximos se calculan dentro de sus respectivas ventanas; no implican simultaneidad.

El usuario percibió fluidez aceptable por Wi-Fi con menor interacción que el día anterior; por Ethernet informó una fluidez subjetivamente similar. La instrumentación demuestra que el flujo Wi-Fi de esta prueba tuvo muchas más interrupciones que Ethernet aun cuando el promedio del HUD era parecido. PresentMon, incluida su métrica de tiempo entre cambios mostrados, mostró dos gaps >100 ms por Ethernet (máx. 266,69 ms), mientras el ritmo de llamadas Present siguió estable. También existen fenómenos de scheduling/composición posteriores a Present; no hay correlación por cuadro con ETW ni evidencia de que esos dos eventos fueran los artefactos de texto.

### 7.2 Localización de pausas de fluidez y efecto del IDR

El cuadro 3237 por Wi-Fi llegó al renderer tras una pausa de 121,74 ms, aunque el host había codificado los cuadros 3236 y 3237 con 17,52 ms de diferencia. La lectura de payload del cuadro 3237 tardó aproximadamente 0 ms una vez leído el encabezado, la decodificación 0,31 ms y Present 0,07 ms. El host recibió su ACK 132,05 ms después de encode. En Wi-Fi, el mayor gap correlacionado de toda la muestra fue 167,30 ms (cuadro 10953), con gap host 16,82 ms, gap de encabezado 167,24 ms y decode 0,38 ms. Se demostró así una interrupción **antes de recibir el cuadro completo en Windows**, sin demora proporcional en decode o presentación para ese cuadro. El componente preciso del tramo de transporte (red Wi-Fi, TLS/puente y pipes) requiere instrumentación adicional si persiste el problema sobre una red equivalente. Las muestras `ss` de 45 s mostraron 4.720 bytes retransmitidos adicionales de ~81 MB transmitidos, y la estación Wi-Fi incrementó 2.539 reintentos de enlace con cero transmisiones fallidas; no hay correlación por paquete con los gaps anteriores.

Se verificó una segunda situación en el cuadro IDR 2940. El host codificó cuadros consecutivos con gap 20,40 ms, pero demoró 73,36 ms escribiendo el cuadro de 747.160 bytes al transporte local. El renderer recibió su encabezado, tardó 102,19 ms en leer ambas cargas, decodificó en 0,99 ms y presentó en 0,09 ms. Gap de Present 113,05 ms. Otros cuadros IDR 2578, 3118, 3299 y 3480 coincidieron también con gaps >60 ms y tiempos de lectura de payload de 28–41 ms.

| Métrica IDR | Wi-Fi | Ethernet |
|---|---:|---:|
| IDR observados en intervalo correlacionado | 52 | 60 |
| Tamaño IDR mediano / máximo (KB decimales) | 701 / 776 | 295 / 767 |
| Tamaño P-frame mediano (KB) | 20,7 | 7,9 |
| Tiempo writer IDR P50/P95/máx (ms) | 13,16/28,22/73,36 | 0,46/1,49/2,89 |
| Encode IDR P50/P95/máx (ms) | 17,90/18,77/26,89 | 7,61/10,50/12,10 |

En Wi-Fi 46 de los 52 IDR estuvieron asociados a un gap de presentación >33,3 ms (gap anterior al IDR); 15 a gaps >50 ms. En Ethernet el contenido fue menos pesado, aunque también se observaron cuatro IDR de al menos 500 KB y uno de 767 KB. La gran diferencia de tamaño entre los IDR del escritorio real y los del objetivo GTK anterior explica por qué el ensayo sintético no reveló este comportamiento. El refresh periódico cumple su función de recuperación de referencias, pero su tamaño y tiempo de entrega son parte del problema de ritmo observado con contenido real y Wi-Fi. La comparación no demuestra que desactivar IDR solucione toda la degradación: 37 de los 38 gaps Wi-Fi >100 ms tuvieron un cuadro P como siguiente presentación.

Próxima corrección a evaluar bajo autorización: medir y acotar tamaño/ritmo de IDR de ambos flujos sin comprometer legibilidad, evitando aumentar indiscriminadamente su frecuencia. Comparar en contenido controlado de escritorio pesado por ambos medios (mismos cuadros, tamaño de stream y cadencia), medir tiempos de relay y ACK y, según evidencia, elegir ajuste de presupuesto de encoder, control de ráfagas o estrategia de refresh. Conservar la arquitectura TLS y el requisito Dual420, sin cambios aún en el motor habitual.

### 7.3 Artefacto reproducido en selección de texto

Durante la sesión por Ethernet el usuario informó artefactos al resaltar texto. Aclaró posteriormente que el resaltado deja restos visuales y las letras parcialmente ilegibles al deseleccionar, durante 1–2 s o algunos segundos; no se trataba de las líneas rojas de la incidencia anterior. El reporte quedó marcado el 22 de diciembre a las 09:02:14 ART, tras usar el escritorio durante ~132 s. Alrededor de esa marca (±5 s) se codificaron 600 cuadros, 200 repeticiones, encode máximo 13 ms, cuatro IDR y ningún gap de presentación >33,3 ms. No se detectaron errores de decode o drain ni solicitudes de refresh del cliente. Por consiguiente la corrupción visual se reproduce incluso con transporte estable por Ethernet. La falta de un error de decode no excluye una imagen visualmente incorrecta, como en la hipótesis inicial H4.

En una sesión adicional por Ethernet el usuario repitió la selección hasta informar una nueva aparición. Autorizó capturas privadas de origen y cliente fuera de Git. El primer intento Windows detectó una ventana local superpuesta, por lo que evitó capturarla; el segundo produjo doce imágenes de la región del renderer a 1690×1370 y capturas `grim` de `gliff-1`. Se emparejaron capturas por cercanía temporal y diferencia de imagen; los disparos no son simultáneos exactos ni representan necesariamente el mismo `frame_id`. El usuario indicó que el artefacto podía haber estado visible al volver al frente y desaparecer rápidamente. No se detectaron anomalías rojas usando el primer criterio de detección, que no era adecuado para el defecto de resaltado aclarado después. El análisis de persistencia del resaltado requiere comparar una región estable antes/después de deseleccionar. Las capturas conservadas quedan fuera de Git y sólo se utilizan para el diagnóstico autorizado.

### 7.4 Evidencia visual del video aportado por el usuario

El usuario autorizó una sesión de hasta 10 minutos con un búfer temporal local de 20 s de capturas del compositor y del viewport Windows. Al reaparecer la incidencia a las 09:16:20 ART, se preservó un evento con 45 capturas de `gliff-1` y 36 del renderer visible. Se descartó el búfer final que no correspondía a la incidencia. Adicionalmente, el usuario grabó el video `C:\Users\Tachii-4Gaming\Videos\po-link-artefacts.mp4` (30,8 s, 1696×1440, 30 FPS, SHA-256 `321b2ec822c1f1acdef8d3ab4dd83e987c088463d65f6340b405928db44b089c`). Se conservó una copia privada fuera de Git. Se revisaron sus cuadros con Video Understanding y se inspeccionó la región afectada en los pares de capturas privadas, sin reproducir contenido personal en este informe.

**Se confirma visualmente el artefacto.** En el video, aproximadamente a los 15,0 s se observan bandas rectangulares de color oscuro/violeta y partes de letras degradadas dentro del resaltado. A 15,5 s la selección se ve limpia. A 16,5 s, al modificar la selección, quedan bloques del resaltado anterior y fragmentos de fondo sobre letras que ya deberían verse normales. A 17,0–17,5 s coexisten porciones de resaltado anterior con una selección nueva en otra región. A 18,0 s el texto vuelve a la apariencia limpia. La recuperación por zonas y la forma rectangular del defecto son compatibles con un problema de reconstrucción temporal de la imagen comprimida o del buffer de video. El video por sí solo no distingue el encoder del decoder.

La comparación de las capturas directas del evento aporta evidencia adicional. En la imagen Windows `20261222T121616120Z.png`, el primer bloque de texto con selección muestra regiones rectangulares de distintos tonos, líneas oscuras y bordes degradados. En las capturas del compositor cercanas `20261222T121615554Z.png`, `20261222T121615991Z.png` y `20261222T121616444Z.png` se ven los estados de selección/desselección con texto correctamente dibujado. Para la región de las primeras líneas donde ambos lados muestran seleccionados los mismos tramos, las capturas de host con selección presentan un fondo violeta uniforme, mientras el renderer tiene bloques irregulares. En un recorte común de 640×195 píxeles, de 76.046 píxeles cuyo color uniforme en el host era RGB `(92,59,153)`, 7.862 (10,34 %) tuvieron diferencia >32 en al menos un canal en la captura Windows afectada, máximo 122. En la captura Windows posterior de las 12:16:16,618 UTC frente al host próximo, la proporción bajó a ~2,18 %. Se trata de una aproximación por tiempo/contenido, no de una comparación estrictamente simultánea ni una medición de pérdida de color 4:4:4. La forma y localización de los bloques son visibles incluso en los tramos de selección comunes, y el patrón se confirma independientemente en el video del usuario.

Esto delimita el defecto al trayecto entre la imagen que se observa al capturar el compositor y la imagen mostrada en Windows. Aún puede estar en la captura DMA-BUF específica de Gliff, la conversión Dual420, el encoder VA-API, las referencias H.264, la decodificación GPU o la composición. La captura `grim` usa su propia solicitud al compositor y no demuestra que el buffer DMA-BUF que recibió Gliff haya sido idéntico. No se detecta el defecto en las capturas fuente examinadas.

La grabación tiene metadata `creation_time=2026-12-22T12:16:06Z` con resolución de un segundo. Según la traza host, se emitieron IDR aproximadamente a los offsets 0,043; 3,058; 6,072; 9,090; 12,106; 15,123 y 18,142 s respecto a ese origen. La limpieza visible de los artefactos alrededor de 15,5 y 18 s es compatible con esos refresh, considerando incertidumbre del inicio de la grabación y de los relojes. La correlación aproximada no establece que el primer IDR posterior corrigiera cada instancia.

En la ventana 15–18,5 s del video, la correlación con los logs muestra 210 cuadros recibidos, decode máximo 0,534 ms, lectura máxima de payload 2,775 ms y gap máximo de presentación 25,265 ms. Se observó el artefacto mientras el flujo mantenía cercanos a 60 FPS y sin un bloqueo de decodificación o transporte relevante en esa ventana. La incidencia visual y las pausas de fluidez de Wi-Fi son problemas diferentes desde el diagnóstico por etapas; ambas pueden coexistir.

### 7.5 Resultado de la investigación y continuación

- **Fluidez:** se identificaron pausas anteriores al decoder de Windows en uso real Wi-Fi. Los IDR voluminosos se asociaron a varios gaps; por Ethernet se redujeron sustancialmente las pausas de recepción, con contenido real de distinto bitrate. Pendiente comparar contenido idéntico de texto pesado por ambos medios y proponer un ajuste que acote carga de los IDR preservando calidad y recuperación. La percepción de fluidez del usuario fue similar en las dos pruebas de uso real, aunque las métricas difirieron.
- **Visual:** defecto reproducido y confirmado por video y capturas independientes. La recuperación parece coincidir con renovación de imagen, sin que esto demuestre el origen. Próximo ensayo específico recomendado: objetivo sintético Chromium/GTK con texto oscuro, selección violeta y alternancia controlada de selección/desselección; guardar buffers fuente y ambos flujos H.264 sólo de contenido sintético, decodificar los mismos access units con decoder de referencia por software y GPU Windows, comparar cada cuadro reconstruido y verificar el momento de divergencia. Si la divergencia ya existe en la decodificación de referencia, investigar capture/split/VA-API y parámetros CBR/VBV; si aparece solamente en Windows, investigar el decoder de referencia y la recombinación Dual420/composición. Medir los resultados a 30/60 FPS, resolución nativa y escala 1,25 antes de modificar el motor productivo. No se adoptó aún una hipótesis de causa raíz específica.

**Estado final:** se completaron y cerraron las sesiones diagnósticas, se detuvo el búfer temporal y se retiraron drop-in systemd, temporizadores y tareas Windows de ensayo. El usuario notificó que había cortado accidentalmente la sesión al guardar la grabación; se comprobó cierre final, panel físico `eDP-1` 2880×1800 escala 2, watchdog inactivo, host activo escuchando por Ethernet `.59` y motor instalado con manifiesto y hash habitual verificados. No se modificaron binario ni preferencias de Windows. El cliente Windows normal quedó abierto listo para conectar. Sin commit/push.

Evidencia privada persistente: `/home/tachi/.local/state/po-link-t20-renderer-diag.h7AINr` (`wifi`, `ethernet`, `artifact`, `artifact-long`, trazas, resultados, scripts, video y pares de capturas del evento), y `D:\dev\po-link-t20-renderer-diag` en Windows. El reporte y el parche diagnóstico son los únicos nuevos artefactos de esta investigación en el repositorio. Los medios y los logs de uso real no se incorporan a Git.

## 8. Aislamiento del encoder y corrección de calidad de texto (22 de diciembre de 2026)

### 8.1 Reproducción sin red, captura Wayland ni renderer Windows

En el mismo Radeon 840M (Mesa 26.3.1, radeonsi gfx1153), se amplió temporalmente `gliff-probe roundtrip` del commit fijado de Gliff. Dos imágenes BGRA sintéticas de 1690×1370 representan texto claro con fondo oscuro y el mismo texto resaltado en violeta. Cada ciclo de 120 cuadros selecciona durante los cuadros 90–99 y vuelve a deseleccionar desde el 100. Se fuerza IDR cada 180 cuadros. Se codifican ambos flujos Dual420 por VA-API y se comparan los cuadros reconstruidos por OpenH264 en CPU con sus fuentes correspondientes, compensando su latencia de un access unit. Se cuentan píxeles de una región de 1150×480 con diferencia absoluta mayor a 32 en algún canal RGB. El PSNR mínimo se mide sobre la imagen completa. No se usa contenido del usuario.

| Bitrate objetivo por flujo | Variante | Píxeles alterados al deseleccionar (100) | Cuadro 101 | Cuadro 110 | PSNR mínimo |
|---|---|---:|---:|---:|---:|
| 0,5 Mbps | Original | 141.131 | 84.580 | 25.186 | 21,1 dB |
| 0,5 Mbps | QP máximo 28, inicial 26 sin condición (experimental) | 1.262 | 339 | 43 | 37,2 dB |
| 3 Mbps | Original | 27.536 | 12.331 | 4 | 23,3 dB |
| 3 Mbps | QP máximo 28, inicial 26 | 2.111 | 281 | 11 | 37,6 dB |
| 12 Mbps | Original | 3.277 | 308 | 2 | 27,8 dB |
| 12 Mbps | QP máximo 28, inicial 26 | 1.027 | 102 | 3 | 38,5 dB |

Los seis ensayos de 240 cuadros decodificaron 240/240. El caso original a 0,5 Mbps seguía presentando 20.880 píxeles alterados en el cuadro 119, después de 20 cuadros deseleccionados (unos 333 ms a 60 FPS). A 3 Mbps hubo una reducción del 92,3 % de píxeles alterados en el primero y del 97,7 % en el segundo. El mismo defecto de calidad temporal puede aparecer en la salida del encoder con un decoder independiente. Esto demuestra una vía causal concreta de degradación en VA-API/CBR del equipo. La identidad exacta con todos los artefactos del video real sigue pendiente de confirmación durante uso prolongado.

### 8.2 Corrección y límites de aplicación

Se comparó también QP máximo 32: a 3 Mbps dejó 6.511 píxeles alterados en el instante de deseleccionar, frente a 2.111 con QP 28. A 0,5 Mbps el límite 28 aumentó los bytes totales de 353.970 a 875.861 y el mayor paquete combinado de 29.389 a 155.508 bytes. A 3 Mbps el total varió de 1.559.091 a 1.542.151 bytes y el máximo de 164.833 a 169.529. A 12 Mbps el total descendió de 2.581.337 a 2.547.784 bytes y el máximo subió de 192.460 a 230.390. Por ello se limita el cambio al driver radeonsi gfx1153 probado y a un presupuesto CBR por flujo igual o superior a 0,02 bits/píxel/cuadro (aprox. 2,78 Mbps a 1690×1370 y 60 FPS). Por debajo de ese presupuesto se restablece explícitamente QP máximo 51 en ese driver, ya que VA-API define cero como valor ignorado. Se conserva la respuesta de CBR habitual en ese tramo. El límite de QP puede incrementar el tamaño de algunos cuadros, por lo que sigue siendo necesario evaluar el efecto sobre el enlace Wi-Fi.

Parche [calidad de texto Radeon](../apps/video-engine/patches/gliff-v0.5.1-t20-radeon-text-quality.patch). En los ensayos de confirmación de 360 cuadros se superó el umbral PSNR de 30 dB del probe en 60 FPS a 3 Mbps con OpenH264 (mínimo 37,6 dB) y decoder VA-API (37,6 dB), en 30 FPS a 1,5 Mbps con OpenH264 (37,8 dB) y en 60 FPS con adaptación de 12→3→12 Mbps (37,8 dB). Los cuadros reconstruidos por ambos decoders tuvieron métricas de región prácticamente idénticas. Se probaron los parámetros de framerate del encoder; la ejecución offline del probe no es una medición de cadencia de presentación en tiempo real. Las 53 pruebas de gliff-server y 21 de gliff-va pasaron, incluida la regresión que delimita driver, modo y presupuesto.

Reproducción con [generador sintético](experiments/t20-selection-fixture.py) y [parche temporal del probe](experiments/gliff-v0.5.1-t20-selection-probe.patch), aplicable sobre el commit upstream fijado. Ejecutar en Linux con pycairo ya disponible:

```bash
python /ruta/po-link/docs/experiments/t20-selection-fixture.py /tmp/selection-fixture
cargo build --offline --locked --release -p gliff-probe
POLINK_SELECTION_DIR=/tmp/selection-fixture POLINK_SELECTION_FPS=60 GLIFF_VK_ENCODE=0 \
  target/release/gliff-probe --video gpu --render-node /dev/dri/renderD128 \
  roundtrip --width 1690 --height 1370 --frames 240 --bitrate 3000000 --decode cpu
```

La variante final con QP máximo 51 explícito para el presupuesto bajo repitió exactamente los resultados de deselección inicial del original a 0,5 Mbps. En el ensayo de adaptación 3→0,75→3 Mbps decodificó 360/360 cuadros, PSNR mínimo 37,5 dB y 1.205.292 bytes totales. En el tramo reducido el promedio de bytes equivalió a 1,77 Mbps combinados frente a 1,5 Mbps objetivo, con el estímulo de selección; por tanto no se garantiza un límite estricto de tráfico ni se confirma que el driver resetee inmediatamente su estado interno de control de tasa.

Las pruebas de calidad originales se realizaron con la misma secuencia y el límite QP sin condición para las tres tasas. La versión final condicionada se verificó a 3 Mbps, además de las condiciones descritas arriba. Evidencia local privada: `~/.local/state/po-link-t20-selection` (fixtures íntegramente sintéticos y logs).

### 8.3 Validación de la ruta nativa Omarchy–Windows

Tres sesiones autenticadas por Ethernet (1 Gbps), 45 s cada una, 1690×1370, escala 1,25, captura DMA-BUF, VA-API y Dual420, WPF habitual y renderer D3D11 instrumentado. Objetivo GTK fullscreen con selección sintética repetida cada seis segundos, barra animada y cinco colores de referencia. Se excluyen los tres segundos extremos de las muestras de HUD. Los intervalos corresponden a presentaciones nuevas del renderer dentro de la ventana de medición.

| Métrica | Original a 60 FPS | Candidato a 60 FPS | Candidato a 30 FPS |
|---|---:|---:|---:|
| FPS presentados medianos | 59,978 | 59,996 | 29,987 |
| Video Mbps medianos | 7,242 | 6,831 | 4,697 |
| Intervalo de presentación p95 (ms) | 18,913 | 18,145 | 35,257 |
| Intervalo máximo (ms) | 143,541 | 32,425 | 46,390 |
| Intervalos >50 ms | 1 | 0 | 0 |
| Mayor payload recibido (bytes) | 606.278 | 606.281 | 507.670 |
| Errores de decode / descartes en slot | 0 / 0 | 0 / 0 | 0 / 0 |

En cada sesión hubo 38 muestras de los cinco colores, con diferencia máxima de un nivel RGB por canal. Las variantes de 60 FPS registraron 2.279 presentaciones nuevas cada una en la ventana y la de 30 FPS 1.139. Los ensayos de 45 s se realizaron antes del ajuste final que restablece explícitamente QP 51 en presupuestos bajos. En ambas variantes de 60 FPS hubo un fallo de restauración de posiciones al cierre de la sesión, recuperado por el servicio independiente. Se verificó panel físico restaurado, sin snapshot pendiente y watchdog inactivo antes de la siguiente sesión. Las muestras de colores son puntos de control de fidelidad de color, mientras que la medición de errores por píxel del probe evalúa la selección.

Sesión final de 180 s con el binario definitivo, mismo equipo y enlace Ethernet. El estímulo mantiene las selecciones alternadas durante casi tres minutos, con 29 deselecciones registradas por el objetivo. Se agrega medición de la región de texto de Windows (1150×480) con captura exclusivamente en memoria, validando propiedad de las cuatro esquinas por el renderer y conservando sólo el número de píxeles que difieren más de 32 niveles RGB de una referencia deseleccionada estable. Se registra la hora de cada transición de dibujo GTK y se asocian las muestras Windows por UTC, excluyendo ±150 ms alrededor de las transiciones para absorber incertidumbre temporal.

- 168 muestras de la región sintética; 112 asociadas al estado deseleccionado y 56 al seleccionado. Las 112 deseleccionadas tenían referencia válida y registraron cero píxeles con diferencia superior al umbral y cero píxeles con el criterio de violeta residual.
- En 28 muestras obtenidas aproximadamente 211–248 ms después de volver a deseleccionar, también se obtuvo cero en ambos contadores. El muestreo a 1 Hz y la comparación de relojes no permiten excluir defectos de duración inferior a ese intervalo.
- 170 muestras HUD interiores, 59,959 FPS medianos (mínimo 58,826), 5,815 Mbps medianos, 10.140 presentaciones nuevas, intervalo p95 18,897 ms y máximo 29,211 ms, ninguna pausa superior a 50 ms, cero errores de decode y descartes en slot. Mayor payload 602.047 bytes.
- Al cerrar hubo otra incidencia de restauración inicial de posiciones, recuperada por el watchdog independiente. Se verificó panel físico, snapshot eliminado y servicio de recuperación inactivo.

### 8.4 Instalación y estado

Se instaló el binario definitivo Linux SHA-256 `8e211893e23ba7273e726036ed1dc1819a0ef281099d89e2b8a6db429bbbb57a` tras aprobar la prueba de 180 s. Parche SHA-256 `2b7615bf55dc2df240ac1438ed308589639ad11d23da2d78b2e3ee4835ae6545`. Se conserva respaldo verificable del motor inmediatamente anterior y su manifiesto en `~/.local/state/po-link-t20-selection/install-backup.UJzotI`. Aplicación comprobada con git apply --check y reaplicación, fmt, diff --check, build release offline y 74 pruebas unitarias aprobadas (53 servidor + 21 VA-API). Identidad cifrada y manifiesto SHA-256 comprobados, host activo y escuchando por Ethernet. Windows conserva el renderer productivo SHA-256 `30fb5e5eca2111abe778eac4c8ad436a4b5d8af18219acb821d2b0d2a25c986a`; preferencias restauradas y comparadas byte a byte con su respaldo, tareas diagnósticas y drop-in retirados. Sin commit/push.

La corrección elimina el defecto medido de selección en la prueba sintética nativa y reduce de manera objetiva la degradación temporal en la prueba aislada. Queda por confirmar si las instancias observadas en ChatGPT Desktop durante uso habitual desaparecen, en especial tras minutos de interacción y a través de Wi-Fi. Las pausas de recepción por Wi-Fi identificadas en la sección 7 requieren una validación aparte con el ajuste instalado. No se cierra T20.
