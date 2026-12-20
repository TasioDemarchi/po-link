# H1 · T4 — Investigación del rendimiento de Gliff

Fecha 2026-12-20. Base de po-link sincronizada en ambos equipos `b657f5e61de1ed3cbaa623463b4a3449753cbf73`. El usuario autorizó investigar 60 FPS conservando resolución nativa y color 4:4:4. La hipótesis parte de las mediciones [Wi-Fi y Ethernet](h1-t4-medicion-decision.md). No se modificó el streaming instalado ni el código productivo de po-link.

## Entorno y compilación aislada

- Windows Ryzen 7 7800X3D, RTX 5070 Ti, cliente gliff-win 0.6.0; Omarchy Radeon 840M (RADV GFX1153, Mesa 26.3.1), servidor instalado 0.5.1, AC/performance, controlador GPU con perfil DPM `auto`. Ethernet 1 Gbps, SSH verificado `192.168.68.54` → `192.168.68.59`.
- Se consultó [la release v0.5.1](https://github.com/omacom/gliff/releases/tag/v0.5.1), última versión publicada al momento de este ensayo, y se clonó su código en `/tmp/po-link-h1-t4-opt-hIriSq/gliff`, commit exacto `fc8cb3bf7e940ac8820ca16efb3735c150283061`. Se verificaron Rust/Cargo 1.100.1 y las bibliotecas nativas presentes. El primer build `--offline` falló por falta de `minicbor` en caché; el usuario autorizó descargar los crates en un `CARGO_HOME` temporal. Se ejecutó `cargo build --locked --release -p gliff-probe -p gliff-server` con `CARGO_HOME` y `CARGO_TARGET_DIR` dentro de ese mismo directorio. Build original en 59,31 s y builds posteriores offline exitosos; sin instalación global, sin reemplazar los binarios de Omarchy.
- El [parche diagnóstico](experiments/gliff-v0.5.1-t4-diagnostics.patch), SHA-256 `f8184dba1afd300e13595bc0a69070e71f4959739d9669bb7a2017e6a83a0281`, se aplica únicamente a esa copia externa exacta mediante `git apply --unidiff-zero <ruta-del-parche>`. Se verificó la aplicación inversa sobre el árbol experimental, se compiló con `cargo build --offline --locked --release -p gliff-probe -p gliff-server` y se comprobó `git diff --check`. Binario experimental final `gliff-server` SHA-256 `b07d83959cefd62ebff6b630facd60348797fb73f5c717780d6243d88df615dd`. El código original está licenciado MIT. El parche contiene opciones diagnósticas, no decisiones de implementación aprobadas.

## Hallazgos de código

1. El servidor ya tiene dos backends H.264. [Gliff v0.5.1](https://github.com/omacom/gliff/blob/v0.5.1/docs/architecture.md) usa Vulkan compute para transformar los píxeles y codifica los dos flujos NV12 de Dual420 con VA-API; `gliff-vk/src/pipeline.rs` envía ambos encodes antes de recoger los paquetes, solapando la lectura del primero con el segundo. Usa Vulkan Video como alternativa cuando falta el encoder VA-API; la Radeon 840M declara ambos backends, con una sola cola Vulkan de encode y límite 4096×4096. Cambiar el API de encode no implica por sí mismo mayor paralelismo físico.
2. En [gliff-server/src/rate.rs](https://raw.githubusercontent.com/omacom/gliff/v0.5.1/crates/gliff-server/src/rate.rs), el presupuesto de bytes en vuelo tiene un piso calculado a partir de dos tamaños de cuadro, con mínimo 96 KiB. El envío se detiene cuando no hay espacio para el siguiente cuadro. El estimador del enlace puede interpretar la limitación de entrega como falta de capacidad y reducir el bitrate y la cadencia. El [código de sesión](https://raw.githubusercontent.com/omacom/gliff/v0.5.1/crates/gliff-server/src/session.rs) registra el envío desde el inicio del encode, y el [cliente Windows](https://raw.githubusercontent.com/wynandt/gliff-win/v0.6.0/crates/gliff-windows/src/session/machine.rs) confirma un frame después de que el decodificador termina (independientemente de si produce imagen). Por tanto, la métrica de confirmación incluye procesamiento y scheduling, además del transporte. El campo `queueing_ms` de la traza de `rate changed` imprime `base_rtt_ms`, no mide por separado la cola de red.
3. El servidor solicita la próxima captura al final del ciclo de encode, aunque el capturador trabaja en otro hilo, con cuatro buffers. Se puede estudiar solapar captura y encode manteniendo la política latest-wins y las vidas de los buffers. La codificación, recepción de ACK y el writer comparten el runtime de sesión de un hilo, lo que también afecta la disponibilidad de ACK mientras el encode está ejecutándose.

## Comparación local VA-API y Vulkan Video

Con `gliff-probe roundtrip --width 3392 --height 1384 --frames 120 --video gpu`, dos ejecuciones por backend, Dual420, sin transporte de video. La opción del parche `POLINK_T4_VULKAN=1` cambia temporalmente la selección de backend; no existe en el binario oficial. Se instrumentaron split, submit y espera/recuperación de paquetes. Los tiempos de encode del probe incluyen trabajo adicional a las etapas medidas; el roundtrip también decodifica en la misma GPU.

| Backend | Encode p50/p95 | Split p50 | Finish p50 | Resultado |
|---|---:|---:|---:|---|
| VA-API, 1 | 12,04 / 16,30 ms | 0,93 ms | 7,11 ms | PASS 120/120, PSNR RGB mínimo 54,7 dB |
| VA-API, 2 | 12,11 / 15,69 ms | 0,94 ms | 7,08 ms | PASS 120/120, PSNR RGB mínimo 54,7 dB |
| Vulkan Video | — | — | — | FAIL en ambas ejecuciones: segundo cuadro PSNR 13,4 dB, tercer encode `VK_ERROR_DEVICE_LOST` |

Los dos intentos Vulkan emitieron un fallo GPUVM del contexto de la prueba. Se descartó continuar con ese backend en la configuración actual. Se verificó Hyprland operativo con eDP-1, sin errores de configuración; el probe VA-API instalado posterior volvió a decodificar 10/10 frames, PSNR mínimo 53,1 dB. No se probó Vulkan Video sobre una sesión Gliff en vivo. Todas las pruebas siguientes utilizaron VA-API exclusivamente. La opción Vulkan del parche se conserva como evidencia del experimento fallido y requiere corrección de compatibilidad antes de evaluarse de nuevo.

## Comparación del control de envío

Cinco conexiones independientes sobre Ethernet con el servidor experimental e idéntica configuración, mismo contenido sintético GTK4, salida Gliff a 3392×1384 y 60 Hz, juego cerrado, AC/performance. Cada sesión se midió durante 55 s; para el cálculo de FPS se descartaron diez muestras iniciales y se usaron contadores acumulados en los 44 s siguientes. Se activaron por separado estas variables de entorno del parche (valor `1`):

- `POLINK_T4_CAPTURE_OVERLAP`: solicita el siguiente frame antes del encode actual si no hay solicitud pendiente, conservando el anillo y la política latest-wins.
- `POLINK_T4_ACK_AFTER_ENCODE`: marca el envío luego del encode, para probar la contaminación del estimador por el procesamiento del servidor. El ACK sigue siendo después de decodificar.
- `POLINK_T4_INFLIGHT_4`: eleva de dos a cuatro tamaños de cuadro el mínimo de bytes que permite el presupuesto del enlace, conservando `RateController`, el límite de datos en vuelo y el ladder originales. Es una opción experimental acotada, no un límite de latencia validado.
- Todas juntas: combinación de las tres opciones. `POLINK_T4_VULKAN=0` en todas. Se mantuvo `RUST_LOG=info,gliff_server=debug,gliff_vk::pipeline=debug` para correlacionar eventos.

| Variante | FPS presentadas/decodificadas | Cap | Bitrate | Encode p50/p95 | Espera finish p50/p95 | ACK desde cola p50/p95 |
|---|---:|---|---:|---:|---:|---:|
| Base instrumental | 28,94 | 30 | 9,47 Mbps | 17,64 / 20,86 ms | 15,89 / 16,02 ms | 15,11 / 35,96 ms |
| Captura solapada | 32,85 | 30/60 | 10,95 Mbps | 17,31 / 20,52 ms | 15,85 / 16,00 ms | 18,46 / 35,35 ms |
| ACK después de encode | 28,89 | 30 | 9,20 Mbps | 17,65 / 20,86 ms | 15,88 / 16,02 ms | 15,29 / 35,96 ms |
| Piso de cuatro cuadros | **56,35** | 60 | 36,17 Mbps | 8,48 / 11,49 ms | 6,64 / 7,02 ms | 17,77 / 20,69 ms |
| Combinación | **56,29** | 60 | 33,90 Mbps | 8,46 / 11,49 ms | 6,65 / 7,00 ms | 17,73 / 20,57 ms |

En cada caso, 45/45 muestras de la ventana de medición conservaron la resolución real 3392×1384; las configuraciones y los contadores de Sharp colour registraron Dual420, cero imágenes 4:2:0, cero errores de decode. Las FPS decodificadas y presentadas coincidieron. El incremento del presupuesto permitió que el control adaptativo conservara el cap 60 durante toda la muestra y casi duplicara las FPS respecto de la base. La escritura de frames mantuvo p95 ≤0,45 ms. El número de bloqueos explícitos por presupuesto fue 40 en base, 113 con captura solapada, 23 con ACK después de encode, 4 con piso de cuatro cuadros y 0 combinado.

Las trazas muestran además una relación importante entre cadencia del encoder y tiempo real de recuperación de los dos paquetes: ~15,9 ms a 30 FPS frente a ~6,6 ms a 60 FPS, con el split prácticamente igual (~1,56 ms p50). El tiempo mediano de encode de 17,6 ms medido anteriormente depende del estado del controlador y del encoder; la medición de 8,48 ms demuestra margen de procesamiento con la misma GPU y calidad. No se estableció aún si ese cambio de tiempo es causado por el framerate programado, el control CBR/VBV del driver, la frecuencia del motor multimedia o una interacción entre ellos. La mejora sostenida con el presupuesto de cuatro cuadros identifica una causa corregible; el cambio de timestamp de ACK por sí solo no resuelve la caída y el solapamiento de captura por sí solo produce una mejora modesta.

Se mide `ACK desde cola` desde `queued frame` hasta que el servidor procesa `FrameAck`, luego del decode en Windows. No es una latencia física de entrada a pantalla. El piso de cuatro cuadros mejoró p95 de esa métrica en el ensayo, aunque tuvo un máximo aislado de 107,32 ms (combinado 23,29 ms). Sería necesario repetir bajo condiciones variadas y acotar la cola de vídeo antes de adoptar un cambio permanente. Las 56 FPS obtenidas dejan aproximadamente 3,7 FPS respecto al objetivo SPEC de 60, y el usuario requiere conservar resolución y color nativos.

## Confirmación sin trazas y resultado

Una sexta conexión independiente, de 75 s (65 muestras, 64,52 s tras descartar las diez primeras), con solo `POLINK_T4_INFLIGHT_4=1` y `RUST_LOG=info`, obtuvo **56,46 FPS decodificadas y presentadas**, cap 60 en todas las muestras, bitrate 39,87 Mbps, decode medio 5,90 ms, RTT ICMP medio 0,08 ms, 3392×1384 en 65/65 muestras, Dual420 y cero errores. El resultado confirma que la mejora no depende de las trazas detalladas y es reproducible en dos conexiones con el ajuste aislado, más la variante combinada.

El cambio es un candidato de optimización para H1: diseñar un presupuesto de datos en vuelo sensible a los tiempos de confirmación por cuadro y al volumen de bytes, manteniendo una cota que evite acumulación de imágenes antiguas. El prototipo de cuatro cuadros puede servir para validación LAN, pero debe comprobarse con pérdidas de red, resize, reconexiones y latencia total antes de integrarse. Priorizar esa vía frente a cambios de códec o resolución. Si el objetivo de 60 FPS estricto sigue siendo necesario, la siguiente investigación sería la cadencia de captura/pacing y el pequeño déficit restante de unas 3,5 FPS. No se recomienda la ruta Vulkan Video probada hasta corregir el fallo del driver/backend.

Validaciones del experimento: `cargo test --offline --locked --release -p gliff-server` ejecutó 48 pruebas, todas exitosas; con `POLINK_T4_INFLIGHT_4=1`, `cargo test --offline --locked --release -p gliff-server rate::tests` ejecutó 21 pruebas de adaptación simulada, todas exitosas. Se verificó cierre limpio de las seis sesiones (`complete=true`, `end=bye`, `ssh_exit=0`), recuperación del panel, DPMS, workspaces y cinco hashes de configuración/estado. Perfil performance conservado, DPM `auto`, paquete instalado `gliff-server 0.5.1` intacto, sin servidores Gliff activos. No se distribuyeron los binarios experimentales. Logs privados en `%TEMP%/po-link-h1-t4-opt-live` y `/tmp/po-link-h1-t4-opt-hIriSq`.

El usuario considera que 30 FPS estables pueden ser suficientes para desarrollo y trabajo. La futura transmisión inversa Windows→Omarchy para juegos exigirá evaluar por separado captura/encode del host Windows, decode en Linux, entrada y latencia de juego. El flujo inverso y gaming pertenecen a las versiones posteriores especificadas (V1.1 y V2), y los resultados actuales corresponden únicamente a Omarchy→Windows. T4 permanece en progreso y el umbral de 60 FPS de SPEC se conserva hasta decisión explícita del usuario. Queda también pendiente la validación de latencia total, ajuste tras el gesto y la revisión independiente de H1.

## Trabajo restante para cerrar T4

| Objetivo | Evidencia actual | Validación pendiente |
|---|---|---|
| Conexión vinculada <5 s | 1,23–1,33 s en tres arranques por red mixta | Repetir desde el arranque del cliente por Ethernet, con el candidato elegido |
| Movimiento continuo a 60 FPS | 56,35–56,46 FPS nativos 4:4:4 por Ethernet con el piso experimental de cuatro cuadros | Confirmar el criterio V1 con el usuario; si mantiene 60 FPS, resolver el déficit restante y repetir en varias cargas |
| Latencia total de interacción <30 ms | RTT ICMP <1 ms por cable; ACK, encode y decode medidos por separado | Medir extremo a extremo desde una entrada reproducible de Windows hasta la respuesta visible en la pantalla Windows, con método y precisión registrados |
| Adaptación <1 s tras finalizar resize | 138–180 ms internos desde envío hasta primera imagen, pero polling insuficiente para medir el gesto completo | Repetir con la configuración candidata, correlacionando el final de resize de Windows con la primera presentación en el nuevo modo |
| Impacto del juego <5 % | Enshrouded, 1,11 % con Gliff original visible a 1584×928 en red mixta | Repetir con el candidato final en Ethernet, a resolución máxima, en las tres condiciones previstas |
| Robustez del ajuste de envío | 48 pruebas Rust, 21 simulaciones de tasa y conexiones nativas con recuperación | Validar el presupuesto en sesiones largas con resize, cambios de contenido y variación/pérdida controlada de red; comprobar cola y recuperación antes de adoptar |
| Decisión de motor y dependencias | Gliff candidato, parche reproducible; licencias MIT/BSD registradas | Resolver y documentar inventario transitivo, modalidad de integración/distribución y obligaciones H.264, decidir continuar o replantear |

La aceptación de todos los objetivos vigentes, o una revisión explícita de los objetivos por el usuario, permite cerrar T4. Luego corresponde verificar H1, registrar referencias Git y evidencia de ambos equipos y solicitar la revisión independiente según AGENTS.md. H2 comienza solamente después de esa aprobación o autorización explícita para omitirla.
