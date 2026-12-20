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
