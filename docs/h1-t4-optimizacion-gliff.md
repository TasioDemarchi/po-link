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

## Validaciones posteriores con el criterio aprobado de V1

Base sincronizada `9a15fcae2e0cd13a13526d23357492806819a98e`, usuario autorizó actualizar SPEC a mínimo de 30 FPS estables, objetivo 60 FPS y ambas cadencias seleccionables desde la app preservando resolución y 4:4:4. El CSV de la repetición optimizada anterior a 3392×1384 confirma 65/65 muestras nativas (aproximadamente un segundo por muestra), mínimo de 55,89 FPS, máximo 57,94, cero muestras inferiores a 30. Se cumple el nuevo mínimo de movimiento bajo la carga de ese ensayo; 60 FPS se mantiene como objetivo de rendimiento.

### Conexión y resize en Ethernet

Tres conexiones vinculadas nuevas del candidato con solo `POLINK_T4_INFLIGHT_4=1` y sin debug, sobre Ethernet 1 Gbps, Sharp colour. Desde `Start-Process` hasta el JSON con primera imagen presentada, polling de 100 ms, se midieron 1294, 1265 y 1231 ms; el campo interno `first_picture_ms` fue 633, 676 y 663 ms respectivamente. Cumplen <5 s. Las dos primeras finalizaron limpiamente, la tercera se usó para las pruebas visuales.

Se ejecutó [el target GTK4 sintético](../scripts/h1-t4-interaction.py) maximizado en la salida virtual y [el medidor Windows](../scripts/h1-t4-measure-interaction.ps1) sobre el cliente. El target cambia el color de fondo según su ancho real, lo que permite detectar con GDI `GetPixel` la primera imagen visible del nuevo modo sin depender de la periodicidad del JSON. Se midió desde `SetWindowPos` hasta el cambio visible y desde su retorno hasta el mismo cambio. El primer ensayo registró cuatro resize válidos (308,93–328,09 ms desde el inicio de la llamada) y se repitió tras corregir el punto de muestreo del marcador de maximización que podía caer sobre el texto. La segunda serie:

| Ventana externa | Modo real | Inicio llamada a color visible | Retorno llamada a color visible |
|---|---|---:|---:|
| 3000×1100 | 2984×1028 | 307,39 ms | 301,51 ms |
| 900×1300 | 884×1228 | 322,25 ms | 319,25 ms |
| 1600×1000 | 1584×928 | 317,21 ms | 314,43 ms |
| 3000×1100 | 2984×1028 | 317,83 ms | 314,43 ms |

El JSON de la misma sesión confirmó resolución real y primera imagen 86–122 ms después del envío del resize en la segunda serie y maximización a 3392×1384. Cero imágenes 4:2:0, sin reconexión. Se verifica adaptación visible <1 s desde un resize Win32 programático en la sesión optimizada. El método no mide el tiempo desde soltar el mouse en un arrastre manual, por lo que se conserva esa comprobación como validación final del gesto nativo.

### Latencia de interacción por software

Por decisión del usuario se midió primero por software (sin cámara de alta velocidad). El medidor envía un clic o tecla de Windows y usa un único reloj monotónico para detectar la transición del cuadrado blanco/negro del target remoto sobre el escritorio Windows con `GetPixel`. Se verifican las entradas en el journal del target. La ejecución usa la sesión optimizada maximizada, y no incluye conmutación física del periférico ni emisión de fotones del monitor. Como control, 100 lecturas de `GetPixel` de un píxel estático registraron mediana 4,69 ms, p95 11,58 ms y máximo 12,63 ms. Esta calibración caracteriza la sonda, no se resta de las mediciones de interacción.

| Carga / entrada | Muestras confirmadas | Mediana | P95 | Máximo | <30 ms |
|---|---:|---:|---:|---:|---:|
| Escritorio estático, clic | 25/25 | 97,63 ms | 100,91 ms | 101,43 ms | 0/25 |
| Movimiento continuo, pulsación de espacio | 25/25 | 97,77 ms | 115,45 ms | 116,19 ms | 0/25 |

Dos intentos intermedios de clic en el target animado no produjeron la transición esperada y se excluyeron; se pasó a tecla de espacio, con 25 eventos del journal confirmados. La medición por software no demuestra cumplimiento de <30 ms y constituye evidencia de un problema de latencia en esa ruta de interacción que debe investigarse. El RTT de red y el tiempo ACK medidos previamente son métricas diferentes. La medición física sigue pendiente. Cierre `complete=true`, `end=bye`, `ssh_exit=0`, panel, DPMS, workspaces ocupados y cinco hashes restaurados y verificados. Logs privados de esta sesión en `%TEMP%/po-link-h1-t4-close` y `/tmp/po-link-h1-t4-close-7x0aGE`.

### Inventario y decisión preliminar de integración

Se generó [inventario del servidor Linux](h1-t4-gliff-server-dependencies.txt) mediante `cargo tree` offline con dependencias normales del objetivo Linux de la copia autorizada, 114 entradas únicas incluyendo crates propios. Las expresiones de licencia declaradas incluyen MIT, Apache-2.0 (incluidas alternativas y excepción LLVM), BSD-2-Clause, BlueOak-1.0.0, ISC, Unicode-3.0, Zlib y Unlicense como alternativa. `openh264` y `openh264-sys2` aparecen en el inventario como BSD-2-Clause, aunque las pruebas de video utilicen VA-API. `ldd` del servidor experimental muestra bibliotecas dinámicas libc, libdbus, libdrm, libexpat, libgbm, libgcc_s, libm, libstdc++, libsystemd, libva/libva-drm y libxkbcommon. Las bibliotecas de GPU y Vulkan se cargan también durante la ejecución. Falta consolidar el inventario completo del binario Windows y el expediente de avisos aplicables a la distribución. La [FAQ de Cisco](https://www.openh264.org/faq.html) y la [licencia fuente de OpenH264](https://github.com/cisco/openh264/blob/master/LICENSE) distinguen el permiso de usar el código BSD de la cobertura de patentes de su módulo binario específico. La validación privada no equivale a autorizar distribución de binarios propios que incluyan OpenH264. La adopción y empaquetado requieren resolver la modalidad de integración y sus obligaciones con evidencia; no se aprueba aún distribución. Gliff sigue como candidato por la resolución dinámica y los FPS nativos alcanzados, condicionado especialmente por la latencia medida.

### Impacto en Enshrouded con el candidato experimental

El usuario abrió Enshrouded a 3440×1440 en pantalla completa, DLSS Calidad y sin generación de cuadros, confirmó una escena exigente estable y dejó la posición/cámara sin cambios mientras se automatizaban las capturas. PresentMon portable 2.6.1 con SHA-256 verificado, tres etapas de 180 s cada una (tres intervalos de 60 s), metodología de [medición original](h1-t4-medicion-decision.md). El script de captura incorpora `-FocusGame` para recuperar y verificar el foco después de la elevación de PresentMon; el primer intento de línea base, A, tuvo un cambio de foco inicial y se conservó como control metodológico, excluido de la comparación. A2 repite los 180 s con foco verificado antes de iniciar. Se utilizó el servidor experimental del piso de cuatro cuadros por Ethernet; Gliff se maximizó a 3392×1384 y Sharp colour, con la misma animación GTK4 en B y C. La etapa B minimizada conserva la decodificación de Gliff, como verifican los contadores del cliente.

| Condición | FPS 1 | FPS 2 | FPS 3 | Mediana FPS | 1% low mediana | P99 ms mediana | Pérdida vs A2 |
|---|---:|---:|---:|---:|---:|---:|---:|
| A2 Sin Gliff | 82,53 | 82,47 | 82,23 | 82,47 | 54,80 | 18,21 | — |
| B Gliff minimizado | 74,65 | 74,66 | 74,71 | 74,66 | 52,56 | 18,34 | **9,47 %** |
| C Gliff visible | 76,95 | 76,36 | 75,61 | 76,36 | 53,36 | 18,32 | **7,41 %** |

Mismo PID del juego (21336) y swap chain principal, 0 frames descartados, 0 frames de otras cadenas y `Hardware Composed: Independent Flip` en todas las muestras de las tres condiciones. En C se restauró Gliff maximizado, se puso temporalmente topmost con `SetWindowPos` y se devolvió el foco al proceso del juego antes de arrancar PresentMon. Se verificó ventana visible, geometría exterior 3408×1456, colores cambiantes en el escritorio Windows y aumento de frames presentados mientras el usuario estaba ausente. El flag topmost se retiró al terminar. La visibilidad se verificó por software en esta ocasión.

| Condición | GPU Windows media | Decoder medio | Temperatura | Potencia | FPS Gliff | Bitrate Gliff | Decode Gliff |
|---|---:|---:|---:|---:|---:|---:|---:|
| A2 | 97,59 % | 0,00 % | 59,80 °C | 214,83 W | — | — | — |
| B | 97,01 % | 9,63 % | 58,45 °C | 203,50 W | 56,33 | 42,85 Mbps | 10,17 ms |
| C | 97,36 % | 5,00 % | 59,52 °C | 210,33 W | 29,97 | 22,84 Mbps | 10,59 ms |

Se analizaron 178/179/179 muestras NVIDIA. B y C conservaron 178/178 muestras de stream a 3392×1384, cap 60, Dual420 y cero errores de decodificación. Todas las frames contadas se presentaron según los contadores del cliente. C presentó unos 30 FPS efectivos aunque el cap indicado seguía siendo 60 durante toda la serie. Ambas condiciones superan el 5 % de impacto permitido en SPEC. La prueba original a 1584×928 con Gliff original (1,11 %) queda como evidencia histórica de una carga menor. Es necesario verificar la modalidad de 30 FPS seleccionable y optimizar la actividad cuando se minimiza (T15) sin reducir resolución/color; reducir o suspender video en minimización ya forma parte del alcance V1. Para el estado visible debe investigarse el costo de decode/recombinación/presentación de cuadros en Windows durante carga GPU elevada. No se ha demostrado todavía una configuración que cumpla simultáneamente 30 FPS estables, resolución nativa máxima, 4:4:4 y pérdida del juego <5 % bajo este escenario.

CSV privados guardados en `%TEMP%/po-link-h1-t4-close/game`, SHA-256 de las capturas:

| Archivo | SHA-256 |
|---|---|
| `A2-solo-optimized-frames.csv` | `91b649ab4981a44be16adc8e4e0458b20934de82aa9311c82920c2a1c03f44f7` |
| `B-minimized-optimized-frames.csv` | `2ff5fe9dc05ec4778e15baa1e4c93f99cf97fc80f820bb33981e42d455e06d9e` |
| `C-visible-optimized-frames.csv` | `ac135e41708141068ee1fc163cc392a8239cfb7843f749998e230d127ce76303` |

Finalizada la medición, Gliff cerró limpiamente (`complete=true`, `end=bye`, `ssh_exit=0`, 22562 frames/ACK, cero errores de decode y ninguna imagen 4:2:0), se verificó que Enshrouded permanecía abierto, se detuvo la animación remota y se restauraron el panel, DPMS, workspaces ocupados y cinco hashes de configuración/estado, sin servidor Gliff activo.

### Estado actualizado de aceptación T4

| Criterio vigente | Estado |
|---|---|
| 30 FPS estables mínimo, 60 objetivo, resolución nativa 4:4:4 | Cumplido en movimiento sin juego, con candidato experimental (65 muestras de 55,89–57,94 FPS). Durante la carga máxima visible del juego, 29,97 FPS efectivos; validar modalidad de 30 configurada y estabilidad bajo carga. |
| Conexión vinculada <5 s | Cumplido en tres arranques por Ethernet. |
| Resize <1 s desde el final | Cumplido por método software de resize Win32, pendiente comprobación de gesto de usuario. |
| Latencia total de interacción <30 ms | Incumplida en medición software: medianas de ~98 ms, sin muestras <30. Pendiente instrumentar input, captura, encode, entrega y presentación para localizar la demora; medición física por validar. |
| Impacto juego <5 % | Incumplido a resolución máxima con el candidato experimental: B 9,47 %, C 7,41 %. |
| Decisión, dependencias y licencias | Inventario Linux registrado y Gliff mantenido como candidato; expediente Windows y distribución H.264 pendientes. |

T4 sigue **en progreso**, con evidencia explícita de los dos objetivos que requieren resolución. La siguiente investigación debe aislar la latencia de entrada y presentación de frames en Windows/Linux y validar una política de cadencia y minimización que conserve calidad y reduzca la carga de la GPU del juego; no se reduce ningún otro objetivo de SPEC. H1 conserva la revisión independiente obligatoria.

## Investigación del impacto del juego con cadencia objetivo de 30 FPS

Fecha 2026-12-20. Base sincronizada `12c28b7c15710875d2e5c9ad985f90a08c21edc7`. El usuario confirmó la escena de Enshrouded estable y autorizó aprovecharla para comparar GPU y CPU a 30 FPS. Mismo hardware, 3440×1440 en el juego, salida Gliff 3392×1384, Ethernet, corriente/performance, Sharp colour y movimiento sintético. Se mantuvo el servidor experimental del piso de cuatro cuadros. En una copia aislada se cambió únicamente `const MAX_FPS: u32 = 60;` a `30` en `crates/gliff-server/src/session.rs`, se compiló offline tras la autorización previa de dependencias y se conservó por separado el binario `fps30-bin/gliff-server`, SHA-256 `ee3a9359fbb28cef8ace9eac7b3dfb4a33c84a6e1c0661b6ff3749171ceab697`. Se restauró el código fuente experimental a 60 y se verificó que el binario original regenerado era idéntico al previo (`b07d83959cefd62ebff6b630facd60348797fb73f5c717780d6243d88df615dd`). Alternativamente, la selección de cadencia deberá integrarse en el producto posterior mediante configuración; la constante temporal sirve solo para medir.

Se comparó el mismo codificador GPU en Omarchy y dos configuraciones de gliff-win 0.6.0: `gpu_decode=true` (Media Foundation/D3D11) y `gpu_decode=false` (OpenH264 CPU). La [documentación de gliff-win v0.6.0](https://github.com/wynandt/gliff-win/blob/v0.6.0/docs/settings.md#gpu-decode) describe que ambas rutas pueden reconstruir 4:4:4 y el resultado de decode es equivalente; la ruta GPU de esa versión lee los cuadros de vuelta a CPU y los sube para dibujarlos. Las pruebas de cada sesión confirmaron 88/88 muestras de resolución 3392×1384, Dual420, cero imágenes 4:2:0 y GPU→GPU o GPU→CPU según el caso. Se ejecutaron 90 s por condición, divididos en tres intervalos de 30 s, como cribado comparativo (la aceptación final del juego requiere repetir el método de 180 s). La captura base levantó PresentMon y luego la verificación inmediata de foco falló por una carrera de la transición; se comprobó que el juego tenía el foco y PresentMon terminó su medición temporizada. La telemetría de GPU de base se recuperó para los últimos 66 s. Se corrigió el script para esperar hasta 1,5 s la transición de foco y conservar el error original si no puede detener un proceso elevado. Las cuatro capturas siguientes verificaron el foco. Un mismo PID/swap chain del juego y modo `Hardware Composed: Independent Flip`, cero frames descartados y cero de otras cadenas en las cinco condiciones.

| Condición | FPS juego, 3 intervalos de 30 s | Mediana | Pérdida | FPS stream | Bitrate stream | Decode medio | Decoder GPU Windows |
|---|---|---:|---:|---:|---:|---:|---:|
| A Sin Gliff | 83,42 / 83,27 / 83,17 | 83,27 | — | — | — | — | 0 % |
| GPU a 30, minimizado | 80,37 / 80,43 / 80,18 | 80,37 | 3,48 % | 29,04 | 17,42 Mbps | 10,16 ms | 4,74 % |
| GPU a 30, visible | 80,25 / 80,27 / 80,41 | 80,27 | 3,60 % | 29,07 | 17,06 Mbps | 10,02 ms | 4,80 % |
| CPU a 30, minimizado | 82,52 / 82,53 / 82,52 | 82,52 | **0,90 %** | 29,30 | 15,16 Mbps | 20,81 ms | 0 % |
| CPU a 30, visible | 82,60 / 82,47 / 83,07 | 82,60 | **0,80 %** | 29,32 | 17,18 Mbps | 22,67 ms | 0 % |

La carga media GPU del juego fue 97,48 % en la base parcial y 96,98–97,00 % en los cuatro ensayos. El ajuste de cadencia redujo el impacto a menos del 5 % en ambas condiciones. Cambiar la decodificación a CPU redujo aún más el impacto en esta escena limitada por GPU, al costo de unos 10–13 ms adicionales de decode por cuadro respecto al modo GPU. Los 1% low de juego disminuyeron de una mediana 64,08 FPS en la base a aproximadamente 54,6 FPS con ambos backends a 30. Se verificó la resolución y el muestreo de color, sin cuantificar equivalencia perceptual de las capturas H.264 con diferentes bitrates. La cadencia efectiva de 29,04–29,32 FPS queda ligeramente por debajo de 30 FPS del criterio vigente; aún debe corregirse el pequeño déficit de pacing o validar una tolerancia explícita. La ruta CPU es un candidato de bajo impacto, pero sus tiempos de decode se evalúan junto con la latencia total antes de preferirla. No se modifica la configuración habitual del cliente.

CSV de frames privados en `%TEMP%/po-link-h1-t4-game-modes` (SHA-256):

| Archivo | SHA-256 |
|---|---|
| `A-baseline-frames.csv` | `bf0fe3381d3630c93c42072a984f236252e701e663882ea06efcfc9ecbea6f5f` |
| `gpu-30-minimized-frames.csv` | `fa029904f069ab5fcdf7b3608b2c4de5e8b6117aab706b9b1711c9cfcd8e81d2` |
| `gpu-30-visible-frames.csv` | `3514308d47229ec3b5eaab3a38a1fe34c25232263e6148e3c35bc9f075a5fb04` |
| `cpu-30-minimized-frames.csv` | `24b05188f6b5f5f275b064581e90ba05b9ca5b049cebe9f9daa46537b86c401a` |
| `cpu-30-visible-frames.csv` | `fec3152002a9bac8969090b886c425ee3bd3338bb80a376017927296cdae2ea` |

Se cerraron ambas sesiones sin errores, sin servidor Gliff activo. Recuperados panel/DPMS/workspaces y cinco hashes de Omarchy; Enshrouded se conservó abierto. Logs también en `/tmp/po-link-h1-t4-game-modes-cVEST6`.

## Hallazgo en upstream Windows después de v0.6.0

La última release publicada consultada sigue siendo v0.6.0. El árbol `main` `9c85ce5b76a267dcae13c233bf77ef9ccd9af15e` incorpora [PR #143](https://github.com/wynandt/gliff-win/pull/143), que introduce decodificación D3D11 con superficies NV12 residentes en GPU, recombinación 4:4:4 por shader HLSL y decode en un hilo separado. El repositorio declara evitar la lectura de vuelta a CPU y la siguiente subida de píxeles, y conservar la reconstrucción Dual420. Incluye correcciones posteriores de [#144](https://github.com/wynandt/gliff-win/pull/144), [#148](https://github.com/wynandt/gliff-win/pull/148) y [#149](https://github.com/wynandt/gliff-win/pull/149) para ACK, resincronización y gestión de superficies. Es una optimización directamente relevante a la presión GPU/CPU y a la latencia de interacción, y fue evaluada localmente en la prueba descrita abajo. Un artefacto `release-unsigned` del [workflow de CI 50316835121](https://github.com/wynandt/gliff-win/actions/runs/50316835121) corresponde al commit `46fed40bce8c18294b7330fc767c084b2d0d33cb`, mismo árbol Git `fc0d71dcdfd3fe769e78f35dcc3284d16d0a94a1` que main, ejecución exitosa según API GitHub, SHA-256 de archivo `b63fca35819168174973ed00befd8ae4e772bcee6c5da1b843928815fa0ad325`. El usuario autorizó probar el artefacto CI sin firma. Se descargó mediante la interfaz autenticada oficial de GitHub y se verificó el SHA-256 publicado antes de extraerlo. Artefacto 17234364590; SHA-256 del ejecutable gliff-windows.exe: AC96017FEF030026BE06637AF8FBD493FE2D1BB1F656E83AA4D46BA0F8B746F6. Cliente firmado v0.6.0 conservado.

El [PR #146](https://github.com/wynandt/gliff-win/pull/146) incorpora configuración `max_fps` también en el cliente. Envía el argumento del servidor solo si corresponde; el servidor oficial v0.5.1 no lo admite. La propuesta upstream [Gliff #192](https://github.com/omacom/gliff/pull/192) para `--max-fps` no estaba integrada al momento de esta consulta. La variante temporal de 30 FPS mantiene compatibilidad para las mediciones. El soporte real seleccionable debe implementarse o adoptarse cuando ambos extremos dispongan de la opción.

## Comparación de latencia con zero-copy D3D11

El usuario cerró Enshrouded. Se ejecutaron dos series de 25 pulsaciones sobre el mismo target GTK animado con Gliff maximizado, Ethernet, perfil performance, servidor experimental piso 4 y cap 60, captura nativa 3392×1384 en modo Sharp colour, RTX 5070 Ti. Se usó grab por hover en ambos clientes para evitar la demora de adquisición del foco; dos intentos previos con grab por foco se excluyeron porque GTK no recibió la pulsación. El script comprueba el estado del grab antes de enviar las teclas. Las dos series válidas tienen 25/25 pulsaciones corroboradas por el journal de GTK y finalización complete=true, end=bye, ssh_exit=0.

| Cliente | FPS presentados (ventana maximizada) | Decode p50/p95 informado | Interacción p50 | P95 | Máximo | <30 ms |
|---|---:|---:|---:|---:|---:|---:|
| Firmado 0.6.0 | 56,51 | 5,9/6,9 ms | 70,04 ms | 86,33 ms | 87,00 ms | 0/25 |
| CI zero-copy | 57,12 | 0,4/0,5 ms | 64,95 ms | 70,15 ms | 70,86 ms | 0/25 |

Ambos conservaron la resolución nativa, Dual420 y cero presentaciones 4:2:0 o errores de decode. El cliente CI confirmó explícitamente decoder GPU zero-copy Media Foundation/D3D11. La mediana de interacción mejoró 5,09 ms (7,3 %) y p95 16,18 ms (18,7 %). Los contadores de decode corresponden a la instrumentación interna particular de cada versión: la ruta nueva entrega superficies GPU y los tiempos no garantizan cubrir toda la ejecución GPU. Asimismo tuvo un máximo de decode inicial de 471,81 ms; se requiere validar el arranque y estabilidad prolongada. La serie es breve y sin carga de juego.

### Descomposición de latencia

Parche de diagnóstico [gliff-v0.5.1-t4-latency-instrumentation.patch](experiments/gliff-v0.5.1-t4-latency-instrumentation.patch), aplicado después del parche experimental anterior con git apply --unidiff-zero. Compilación temporal SHA-256 730b620ddcd8030ebc11fcd9255195e79f84d5df53760bba319e3e5d1e193e3f. Marca recepción de tecla espacio por el servidor y timestamp de presentación de cada captura; GTK registra reloj monotónico y UTC de evento/dibujo, Windows registra UTC de entrada y latencia monotónica a GetPixel. Se asociaron las 25 teclas en orden y cada dibujo con la primera captura cuyo timestamp de presentación es posterior al dibujo. Esta asociación es una aproximación temporal: la captura podría contener todavía el cuadro anterior.

| Mediana por etapa | Firmado | CI |
|---|---:|---:|
| Recepción servidor → evento GTK | 4,09 ms | 0,64 ms |
| Evento GTK → dibujo | 8,51 ms | 7,81 ms |
| Dibujo → primera presentación posterior | 16,34 ms | 16,32 ms |
| Dibujo → entrega de esa captura al servidor | 22,38 ms | 21,17 ms |
| Entrega captura → cuadro en cola (incluye encode) | 14,82 ms | 14,55 ms |
| Cola → píxel visible Windows, estimación | 24,71 ms | 16,15 ms |

La estimación entre relojes usó el mejor RTT de 16,52 ms de solicitudes por SSH persistente, desfase Linux +106,25 ms respecto de Windows e incertidumbre mínima ±8,26 ms, sin excluir deriva. El cálculo Windows → recepción servidor incluso produjo -4,64 ms para CI, señal de que el desfase no permite cuantificar esa etapa con precisión; las comparaciones dentro del host y la interacción total usan relojes locales. La evidencia de etapas indica oportunidad principal en captura/presentación y procesamiento previo al envío del host. Un diagnóstico posterior debe identificar la captura que contiene realmente el marcador y separar espera del compositor, pacing, encode y presentación de Windows. El candidato zero-copy merece cribado con Enshrouded a 30 y 60 FPS, manteniendo resolución y color, antes de decidir integración. Aún no cumple la latencia de SPEC.

Registros privados en %TEMP%/po-link-h1-t4-latency-trace y /tmp/po-link-h1-t4-latency-trace-ANTWMP. Restaurados monitor eDP-1, DPMS, workspaces ocupados y cinco hashes de configuración; sin errores Hyprland ni servidor Gliff activo. El perfil performance ya estaba seleccionado por el usuario. No se instaló ni sustituyó ningún binario.

## Enshrouded con cliente CI zero-copy

Base Git común Windows/Omarchy `500b7aac63e03dd1c06b91548b8a1f5f63bba216`. Mismo artefacto CI verificado y servidor experimental VA-API piso 4 (cap 30 y 60, SHA-256 documentados anteriormente). Ethernet en ambos extremos, perfil performance de Omarchy. El usuario preparó Enshrouded a 3440×1440, pantalla completa, DLSS Calidad y sin generación de cuadros; mantuvo el personaje y la cámara preparados para medir. PresentMon 2.6.1 y telemetría de NVIDIA por segundo; seis capturas de 90 s, tres intervalos de 30 s, foco del juego confirmado antes de cada captura. Gliff a 3392×1384, animación GTK4 y Sharp colour. Visible maximizado y temporalmente topmost, con cuatro colores de un mismo píxel confirmados antes de capturar.

| Condición | FPS 1 / 2 / 3 | Mediana juego | GPU media | Decoder medio | FPS stream |
|---|---:|---:|---:|---:|---:|
| A Sin Gliff | 79,80 / 81,90 / 81,85 | 81,85 | 97,61 % | 0 % | — |
| CI 30 minimizado | 80,42 / 80,32 / 80,23 | 80,32 | 97,87 % | 4,85 % | 29,07 |
| CI 30 visible | 80,00 / 100,30 / 108,09 | 100,30 | 97,42 % | 4,93 % | 29,12 |
| CI 60 minimizado | 106,70 / 106,37 / 105,00 | 106,37 | 96,83 % | 9,57 % | 56,44 |
| CI 60 visible | 104,45 / 103,81 / 105,22 | 104,45 | 96,99 % | 9,63 % | 56,47 |
| A2 Sin Gliff | 107,80 / 107,74 / 92,96 | 107,74 | 96,94 % | 0 % | — |

La línea base varió aproximadamente 32 % durante el ensayo sin relación demostrada con el streaming. El salto durante la condición visible a 30 y la caída en el último intervalo de A2 hacen que la comparación de pérdida global sea inconclusa. A modo de cribado, la condición 30 minimizada frente a A muestra 1,87 % de pérdida. Comparar 60 minimizado/visible frente a los primeros 60 s de A2 (107,77 FPS) da 1,30 %/3,08 %, respectivamente, con la salvedad de carga cambiante. Estos porcentajes no acreditan aceptación <5 %. Mismo PID y swap chain principal, cero descartados y Hardware Composed: Independent Flip en todas las muestras. Medición válida del comportamiento del stream.

En las cuatro condiciones, 96/96 muestras de resolución 3392×1384; backend GPU zero-copy Media Foundation/D3D11 confirmado, Dual420 y cero muestras log con presentación 4:2:0 o errores. 6103/6103 cuadros a cap 30 y 11884/11884 a cap 60 presentados durante la sesión completa; decode p50/p95 0,5/0,6 ms informado en ambos casos. 29,07–29,12 FPS efectivos a cap 30, 56,44–56,47 a cap 60. Ambos cierres complete=true, end=bye, ssh_exit=0. Sin servidor activo, recuperación de eDP-1, DPMS, workspaces y cinco hashes de configuración verificada. Artefactos privados en %TEMP%/po-link-h1-t4-zero-copy-game-20261220-131314 y /tmp/po-link-h1-t4-zero-copy-game-nbs0qf.

| CSV de frames | SHA-256 |
|---|---|
| A-baseline | 7A677462FECA6DDF6F520252AF19106196DBAB1E79EB8A136FB8755E67C1AD26 |
| ci-30-minimized | AA4C8ADBF6B9E912DEA9C6D07EDA6C53E145565B1D5D6EB9C270F098733165F1 |
| ci-30-visible | AA39535F22878D53D88FE9231DE36BC0F81D7092C0A91330D547AC0F34D25FFD |
| ci-60-minimized | CD7436F742AF574721E36EEEC38398A8DEB1A49970B892181923AEABF9B6FE25 |
| ci-60-visible | 247D89C2AD13F297F59835D2ADEAC176E2543C53C9B700784FD1A1AA2F14EF32 |
| A2-baseline | 78D2612FE7AD82BCC6C8A5F86ADFBE4BBAE935BF26411846A2C15FE83D2BCA24 |

Se requiere una escena con carga constante y línea base intercalada para verificar impacto con precisión; permanecen pendientes la cadencia mínima exacta y la latencia de SPEC.

### Repetición en escena estable con líneas base intercaladas

El usuario seleccionó otra escena de Enshrouded y confirmó que estaba estable. Se repitieron siete capturas de 90 s (3×30 s), con línea base sin Gliff antes de cada cap y otra después de cap 60. Se conservaron la configuración de juego, la resolución nativa 3392×1384, el color 4:4:4, la animación GTK4, Ethernet y los mismos binarios.

| Condición | FPS 1 / 2 / 3 | Mediana juego | 1% low mediana | P99 ms mediana | GPU media | Decoder medio | FPS stream |
|---|---:|---:|---:|---:|---:|---:|---:|
| A Sin Gliff | 83,17 / 81,82 / 83,45 | 83,17 | 54,91 | 18,17 | 97,32 % | 0 % | — |
| CI 30 minimizado | 82,48 / 82,18 / 82,28 | 82,28 | 54,70 | 18,23 | 97,11 % | 4,80 % | 29,03 |
| CI 30 visible | 81,92 / 82,00 / 81,83 | 81,92 | 54,75 | 18,23 | 97,10 % | 4,92 % | 29,04 |
| A2 Sin Gliff | 82,55 / 80,97 / 79,33 | 80,97 | 54,64 | 18,25 | 97,38 % | 0 % | — |
| CI 60 minimizado | 81,03 / 80,25 / 80,33 | 80,33 | 53,98 | 18,26 | 97,26 % | 9,41 % | 56,59 |
| CI 60 visible | 79,63 / 79,80 / 79,75 | 79,75 | 51,83 | 18,27 | 97,35 % | 9,65 % | 56,47 |
| A3 Sin Gliff | 81,22 / 79,18 / 80,73 | 80,73 | 54,74 | 18,23 | 97,73 % | 0 % | — |

Las medianas de referencia variaron 2,93 % de A a A3 y 0,30 % de A2 a A3. Para una evaluación conservadora de cada par, se usa la mayor de las dos medianas sin Gliff que lo rodean (83,17 a cap 30 y 80,97 a cap 60). La pérdida de FPS medios por intervalo fue:

| Condición | Pérdida frente a mayor base adyacente | Pérdida frente a promedio de bases adyacentes |
|---|---:|---:|
| CI 30 minimizado | 1,07 % | -0,26 % |
| CI 30 visible | 1,50 % | 0,18 % |
| CI 60 minimizado | 0,79 % | 0,64 % |
| CI 60 visible | 1,51 % | 1,36 % |

Las cuatro pérdidas conservadoras están por debajo del 5 % en el cribado; el valor negativo de 30 minimizado en el promedio de bases es variación de la medición. Incluso usando la mayor referencia de toda la serie, 83,17 FPS, la pérdida máxima es 4,11 % (60 visible). El 1% low mediano de 60 visible fue 51,83 FPS frente a 54,64–54,74 FPS de referencias adyacentes; P99 mediano 18,27 ms frente a 18,25/18,23. La diferencia de 1% low debe considerarse junto a la cadencia de juego promedio. La escena y el tiempo difieren de ensayos anteriores de v0.6.0, por lo que no se atribuye una diferencia cuantitativa exacta entre clientes a zero-copy. Esta repetición de 90 s por condición sustenta la viabilidad de impacto, pendiente de confirmación de aceptación con la duración acordada de 180 s por condición.

Mismo swap chain principal y modo Hardware Composed: Independent Flip, cero descartados y cero frames de otras cadenas. 96/96 muestras nativas por condición, 43 ventanas de log por sesión sin presentaciones 4:2:0 ni errores. A cap 30, 6098/6098 cuadros presentados y decode interno p50/p95 0,5/0,6 ms. A cap 60, 11873/11873 y 0,4/0,5 ms. El stream mantiene aproximadamente 29 y 56,5 FPS, respectivamente; falta corregir pacing para alcanzar los 30 FPS exactos de mínimo y 60 de objetivo. La latencia total permanece pendiente. Se recuperó monitor eDP-1, DPMS, workspaces ocupados y cinco hashes, sin errores Hyprland o servidores Gliff activos. Los clientes cerraron correctamente. El juego quedó abierto para el usuario.

Artefactos privados en %TEMP%/po-link-h1-t4-zero-copy-stable-20261220-132736 y /tmp/po-link-h1-t4-zero-copy-stable-hF0DDC.

| CSV de frames | SHA-256 |
|---|---|
| A-baseline | 7180B0E40BD77A46578B70C53D0D16349AFA1AD175EEC45401AC1930FA7EE64B |
| ci-30-minimized | FEE7496CD94DEB851EC4F88D003B48BBC485017B55F138DA7E5338D214E1E8A7 |
| ci-30-visible | 137E33793BA30F7C3CE3CB8E6E7DC1C664508B2E120C96D64C7A8208C37F3864 |
| A2-baseline | D6E8954214C21353D1E6320C9B5D2FCE914381966F9459EC85F1935359BD1BCA |
| ci-60-minimized | AAD79D3CE1603CF5D4409EBBFF2649B0BAB633D29586C3358456EE58D5E4931B |
| ci-60-visible | 46866E4FA79A2AC9021E36E7A4F200F3B01CC8F7F5487801BA15AA7C8562D916 |
| A3-baseline | 0EB41FC8C327E41F6DBFC8D6DC555146A337A08DF0330A3ED22BE1AD9AF9529C |

## Pacing por fase y refresco de la salida virtual

Base común de la prueba `38029604459eb11a18fa46d2ccc1af66b704b33a`. Windows RTX 5070 Ti con el mismo cliente CI D3D11 zero-copy, Omarchy Radeon 840M VA-API, Ethernet, perfil performance y resolución 3392×1384 Sharp colour (Dual420). Sin juego abierto.

En el servidor v0.5.1, después de codificar se programa el próximo envío mediante `(next_send_at + interval).max(t0 + interval)`. En funcionamiento continuo, cualquier demora positiva de inicio del encode desplaza toda la cadencia. El [parche experimental de pacing](experiments/gliff-v0.5.1-t4-pacing.patch), aplicado sobre [el parche de instrumentación](experiments/gliff-v0.5.1-t4-latency-instrumentation.patch) y el de diagnóstico previo, preserva la fase anterior cuando el inicio de encode se retrasa menos de medio intervalo y reinicia desde el inicio real cuando hay un stall de medio intervalo o más. Evita acumular jitter pequeño sin recuperar todas las ranuras perdidas mediante una ráfaga. También permite experimentar con cap 30/60 y refresco temporal de la salida virtual 60/120 Hz. Las opciones POLINK_T4_PHASE_PACING=1, POLINK_T4_MAX_FPS=30 y POLINK_T4_VIRTUAL_HZ=120 son experimentales y se controlan solo desde los wrappers temporales. Se conserva piso de cuatro cuadros y el mismo control de bitrate, resolución y color.

Compilación inicial para las siete variantes SHA-256 `1ee1a60c69f432d8da150ce83352aee09a4204b5046b29441c9f5a51bce20334`, parche original de ensayo `c68109bd0a4b43c1029fe201d183ab5a391a76bffe849b00ae1f74bc07a045e4` (con rustfmt 2024 en la primera copia experimental). Se consolidó el mismo cambio funcional con rustfmt de edición 2021, SHA-256 del parche versionable `c06b0e72ee858454a1ec9eaa0ed1d5db66cc11f043b479d60d55165fdd2a26f8` y del binario final de confirmación `379d96bcbc92a134a0789ce661b214bfa54ea55d0479675b8e5b1178567c9cc8`. Cargo offline release build y 49/49 tests del paquete gliff-server, incluido límite de retraso y recuperación de pacing. Se verificó aplicación del parche sobre la fuente instrumentada con git apply --check y rustfmt --edition 2021 --check. No se instalaron dependencias.

### Comparación de variantes con debug

Siete sesiones nuevas, control con pacing anterior pero mismo binario para aislar opciones, 36 muestras consecutivas de cliente y 25 pulsaciones por sesión sobre GTK4 animado. Cadencia de la etapa maximizada del contador acumulado del cliente, que mide con su reloj monotónico durante 51–53 s; se prefiere frente al cálculo a partir de snapshots periódicos asíncronos. Refresco virtual real confirmado por Hyprland a 60/120 Hz según variante. Grab por hover exclusivamente para las pruebas automatizadas de interacción.

| Cap / refresco / cambio | FPS efectivos | p50 interacción | p95 interacción | Máximo |
|---|---:|---:|---:|---:|
| 60/60 control | 56,712 | 65,67 ms | 71,79 ms | 79,16 ms |
| 60/60 fase | 59,978 | 52,53 ms | 55,02 ms | 69,44 ms |
| 60/120 fase | 59,979 | 53,30 ms | 69,29 ms | 69,89 ms |
| 60/120 fase + captura solapada | 59,988 | 51,13 ms | 68,22 ms | 68,87 ms |
| 60/60 fase + captura solapada | 59,989 | 52,82 ms | 67,39 ms | 67,98 ms |
| 30/60 fase | 30,000 | 82,88 ms | 100,92 ms | 102,45 ms |
| 30/120 fase | 29,995 | 81,28 ms | 101,02 ms | 113,54 ms |

25/25 entradas confirmadas en el journal para cada variante, 0/25 por debajo de 30 ms en cada una. Todas las 36/36 muestras por sesión mantuvieron cap y dimensiones esperadas, cero presentaciones 4:2:0, cero errores de decode y todos los cuadros decodificados presentados. La fase a 60/60, sin solapar captura, dio el mejor p95 y alcanza aproximadamente 60 FPS, con 20,0 % de reducción de mediana y 23,4 % de p95 frente al control. Subir refresco a 120 Hz redujo la espera de captura pero aumentó el costo de conversión y encode; no se adopta para la configuración preferida por ahora.

| Medianas de etapas en Linux (proxy temporal) | Control 60/60 | Fase 60/60 | Fase 60/120 | Fase 30/60 |
|---|---:|---:|---:|---:|
| Recepción servidor → evento GTK | 1,13 ms | 0,38 ms | 0,94 ms | 0,56 ms |
| Evento GTK → dibujo | 6,28 ms | 1,97 ms | 2,51 ms | 9,94 ms |
| Dibujo → primera presentación posterior | 16,38 ms | 16,43 ms | 11,75 ms | 33,04 ms |
| Dibujo → entrega de captura | 22,92 ms | 20,60 ms | 17,89 ms | 37,31 ms |
| Entrega captura → cuadro en cola | 16,07 ms | 10,42 ms | 14,85 ms | 17,86 ms |
| Encode p50/p95 de todos los cuadros | 8,14/11,25 ms | 8,07/9,61 ms | 9,87/12,13 ms | 17,80/18,20 ms |

La asociación dibujo/captura es una aproximación temporal como en la sección precedente. La mediana de conversión GPU (split) fue 1,48 ms a 60/60 fase y 3,18 ms a 60/120 fase; la mediana de espera de paquetes VA-API fue 6,40 ms a 60/60 fase y 16,06 ms a 30/60 fase, aun con split 1,48 ms. La espera de captura/pacing y el mayor tiempo de finalización de VA-API limitan la latencia del modo 30 FPS. El perfil de energía de la GPU leído desde sysfs era auto; falta medir clocks y estados del motor de video bajo cada carga para explicar el incremento. No se alteraron parámetros de energía ni se probó Vulkan Video, descartado anteriormente por errores de GPU.

### Confirmación con logging normal

Se repitió la configuración preferida 60 Hz, fase activa y captura no solapada, con el parche final, logging info (sin trazas de debug) y dos series más largas. 66 muestras consecutivas de cliente y 25 pulsaciones confirmadas por GTK por modo.

| Cap | FPS etapa maximizada | Duración medida | p50 | p95 | Máximo | Máx. intervalo entre cuadros |
|---|---:|---:|---:|---:|---:|---:|
| 60 | 59,892 | 81,646 s | 51,12 ms | 62,76 ms | 63,89 ms | 50 ms |
| 30 | 29,997 | 82,342 s | 83,94 ms | 101,37 ms | 117,51 ms | 37 ms |

A cap 60, 5209/5209 cuadros presentados de la sesión completa, decode p50/p95 0,4/0,5 ms; a cap 30, 2639/2639, decode 0,4/0,4 ms. Las 66/66 muestras por modo confirmaron 3392×1384 con cap esperado, 19 ventanas de log por sesión sin imágenes 4:2:0 ni errores de decode. La cadencia está muy próxima a los objetivos (0,108 / 0,003 FPS de diferencia en la confirmación); no se acredita aún mínimo exacto sostenido de 30, ni latencia <30 ms. El resultado a 60 reduce mediana 22,2 % frente a 65,67 ms del control y 47,7 % frente a los 97,77 ms de v0.6.0 firmado con controlador anterior. Esta última comparación es histórica y no aísla un único cambio. Se debe repetir impacto de juego con el pacing final, porque aumenta el volumen de cuadros enviados respecto del benchmark de zero-copy anterior. La prueba física de latencia también permanece pendiente.

Hashes CSV interacción: final-60 `03C09AC3BC282E55136168817C1F0ECC560D6B6AA347AB0D3E3B956AE592BEA0`, final-30 `840A6991B5EC71EBB48580F477060236647C8C6439CADF9B75343D222A553D45`. Registros privados en %TEMP%/po-link-h1-t4-pacing-20261220-134403 y /tmp/po-link-h1-t4-pacing-PnAl2X. Nueve cierres complete=true, end=bye, ssh_exit=0, cinco hashes y workspaces de Omarchy, panel físico y DPMS recuperados, sin servidor activo ni errores Hyprland. El binario base experimental original conservó SHA-256 b07d83959cefd62ebff6b630facd60348797fb73f5c717780d6243d88df615dd, fuente aislada original verificada por hash. El binario de sistema y el cliente Windows permanecen intactos.

## Viabilidad de una latencia menor a 30 ms con las cadencias V1

Se reanalizaron las trazas de las variantes fase 60/60 y 30/60, sin nuevas sesiones ni cambios de sistema, correlacionando las 25 recepciones de tecla del servidor con el siguiente evento/dibujo GTK y la primera captura cuyo timestamp de presentación es posterior a ese dibujo. Se calcula el tiempo desde recepción hasta entrega de captura y hasta puesta en cola del cuadro asociado con el mismo reloj del host. La captura es un proxy temporal, no confirma que ya contenga el marcador nuevo. No se suma el tiempo de los relojes Windows y Linux ni se restan estimaciones de GetPixel.

| Cadencia | Etapa (proxy) | Mínimo | Mediana | P95 | Máximo | <30 ms |
|---|---|---:|---:|---:|---:|---:|
| 60 | Recepción → entrega captura | 21,55 ms | 22,98 ms | 36,06 ms | 36,18 ms | 21/25 |
| 60 | Recepción → cola cuadro | 30,38 ms | 33,02 ms | 47,01 ms | 48,14 ms | 0/25 |
| 30 | Recepción → entrega captura | 33,73 ms | 47,81 ms | 48,57 ms | 48,81 ms | 0/25 |
| 30 | Recepción → cola cuadro | 51,40 ms | 65,77 ms | 66,48 ms | 66,80 ms | 0/25 |

El cuadro se genera cada 33,33 ms a 30 FPS y cada 16,67 ms a 60 FPS. Una entrada asíncrona puede esperar casi un intervalo completo hasta una oportunidad periódica de cuadro; suponiendo fase uniforme, la espera media ideal es 16,67/8,33 ms. Por ello exigir <30 ms para todas las entradas en el modo de 30 FPS y con cadencia estrictamente periódica no es compatible con esa espera aun antes de encode/transporte/presentación. Una mediana menor a 30 ms no es imposible por definición, pero requeriría una ruta mucho más corta y una espera de captura/encode/presentación significativamente menor que la observada. A 60 FPS tampoco hay imposibilidad por la cadencia, aunque la ruta actual del host ya consume el presupuesto de 30 ms antes de enviar el cuadro en las 25 muestras proxy. La confirmación software con logging normal dio 51,12 ms y 83,94 ms de mediana, respectivamente para 60 y 30 FPS, con p95 62,76/101,37 ms.

La evidencia demuestra la limitación de la implementación y el hardware probados, no un límite universal de Gliff ni de 4:4:4. Lograr una mejora adicional exigiría modificar la coordinación de captura, manejo de entradas y encode y comprobar el compositor/presentación, potencialmente con una ruta de presentación o refresco diferente. La prueba de 120 Hz ya mostró que aumentar refresco solo no elimina el problema. Para trabajo y desarrollo, evaluar la viabilidad con objetivos de mediana por modo coherentes con los valores observados; mantener <30 ms como objetivo de optimización posterior si el usuario lo autoriza. El gaming inverso de V1.1/V2 requiere su propia validación, hardware y criterios. No se presume latencia física medida ni se modifica SPEC sin decisión del usuario.
