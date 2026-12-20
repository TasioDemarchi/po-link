# H1 · T4 — Medición y decisión

Fecha: 2026-12-20. Base H1 `edce110aade5c2bd731f2c561939f024f7bb7aaf`. Inicio T4 efectivo con ambos clones limpios y sincronizados en `57b57106d779e070e68d4fb3725ee5a31ebb79c2` (incluye el adelanto visual T17, que no interviene en estas pruebas).

## Entorno y herramientas

- Windows 26H2, PC gamer Ryzen 7 7800X3D, NVIDIA RTX 5070 Ti, driver 621.47 (32.0.16.2147), monitor 3440×1440@165 Hz. Windows conectado al Deco por Ethernet.
- Notebook Omarchy 4.6.1 / Hyprland 0.57.2, AMD Radeon 840M, Mesa 26.3.1; panel eDP-1 2880×1800@60.001, escala 2, activo durante la prueba. Conexión Wi-Fi al Deco, alimentación inicialmente de batería (`AC online: 0`) y posteriormente de corriente, con el perfil performance seleccionado por el usuario. Al no disponer de Ethernet en la notebook durante esta sesión, el enlace es mixto Ethernet/Wi-Fi; se conserva el umbral Ethernet de SPEC.
- Gliff server 0.5.1 y cliente Windows gliff-win 0.6.0, perfil Sharp colour (Dual420, reconstrucción 4:4:4), encoder y decoder GPU, SSH autenticado con identidad ya verificada. Una sesión activa. Sin portapapeles.
- PresentMon console 2.6.1 x64 portable, [release oficial](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.1). Descarga autorizada por el usuario, firma Authenticode válida de Intel y SHA-256 `809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a` coincidente con el digest publicado. La primera captura sin elevación falló con acceso denegado al iniciar ETW (código 6); se autorizó ejecutar únicamente PresentMon como administrador mediante UAC. No se instaló software global ni se modificó la pertenencia a grupos del sistema.
- `nvidia-smi` recoge uso de GPU, decoder, encoder, temperatura, potencia, frecuencia y memoria a intervalos de 1 s. [`PresentMon console`](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md) registra los frames presentados mediante ETW; se seleccionó `--v1_metrics` para calcular FPS del juego a partir de `msBetweenPresents`.

## Prueba de impacto en Enshrouded

Juego local en pantalla completa 3440×1440, DLSS Calidad, sin generación de cuadros, resto de ajustes gráficos habituales conservados durante las tres condiciones. El usuario eligió una escena exigente, estabilizó la carga y mantuvo la posición y cámara durante las capturas. El mismo proceso Enshrouded (PID de prueba 22120) y swap chain principal se mantuvieron en toda la serie; no hubo cambios de resolución de juego, modo de presentación significativo ni SyncInterval (1).

En cada condición se capturaron 180 s consecutivos de frames después de un retardo de 10 s para recuperar el foco tras UAC. Cada registro se divide en tres ventanas consecutivas de 60 s. Las ventanas de una condición son muestras temporales del mismo recorrido, no tres ejecuciones independientes. El promedio de cada ventana es `1000 / promedio(msBetweenPresents)`; el 1% low se calcula como `1000 / promedio` de los intervalos del 1% más lento y p99 se obtiene de la distribución de intervalos. Se usa la mediana de los tres FPS medios para comparar condiciones. Se seleccionó el swap chain con más frames y se verificó que no existieron frames de otros swap chains. Los CSV privados se conservaron fuera de Git.

Condiciones:

- A: juego sin Gliff ni servidor remoto activo.
- B: juego con Gliff minimizado, transmitiendo una animación GTK4 en una salida `gliff-1` a 1584×928@60, escala 1. Se verificó que el stream seguía funcionando y decodificando durante la minimización.
- C: idéntico stream restaurado y puesto temporalmente encima del juego, sin cambiar el modo de pantalla ni los ajustes del juego. El usuario confirmó que Gliff era visible y volvió a enfocar Enshrouded. El flag topmost se retiró al finalizar.

La animación controlada (`scripts/h1-t4-motion.py`) genera franjas de color en movimiento y un contador, sin capturar aplicaciones reales. Se ejecutó nativamente sobre la salida virtual y registró aproximadamente 60 llamadas de dibujo/s en el host. Contrasta con las muestras de decodificación de video del cliente, del orden de 55–57 FPS durante el juego. El stream mantuvo `GPU→GPU`, 4:4:4, 60 Hz de salida y tasa de video variable aproximadamente 12,7–14,1 Mbps en las muestras B/C. PresentMon obtuvo los siguientes datos:

| Condición | FPS intervalo 1 | FPS intervalo 2 | FPS intervalo 3 | Mediana FPS | Mediana 1% low | Mediana p99 (ms) | Frames descartados |
|---|---:|---:|---:|---:|---:|---:|---:|
| A Sin Gliff | 81,33 | 83,22 | 82,91 | 82,91 | 54,46 | 18,20 | 0 |
| B Minimizado | 82,69 | 83,19 | 83,43 | 83,19 | 52,34 | 18,25 | 1 |
| C Visible | 81,99 | 80,91 | 82,07 | 81,99 | 54,21 | 18,28 | 0 |

Impacto calculado como `100 × (mediana_A - mediana_condición) / mediana_A`: B −0,34 % (variación dentro de la dispersión de A); C +1,11 % de pérdida. Ambos escenarios se mantienen por debajo del máximo de 5 % en este ensayo concreto. La mediana 1% low de B es 3,9 % menor que A; la de C es 0,46 % menor. El primer intervalo C presentó un 1% low de 49,12 FPS, por lo que estos resultados no excluyen caídas puntuales. Todas las muestras A y C fueron `Hardware Composed: Independent Flip`; B registró ese modo en 14958/14959 frames y un frame en `Hardware: Independent Flip`.

Telemetría aproximada de GPU de Windows, promediando los registros de un segundo y omitiendo las diez muestras iniciales de retardo:

| Condición | GPU | Decoder | VRAM (MiB) | Potencia (W) | Temperatura (°C) |
|---|---:|---:|---:|---:|---:|
| A | 96,94 % | 0,00 % | 9280 | 197,24 | 58,19 |
| B | 96,98 % | 3,32 % | 9417 | 195,55 | 57,98 |
| C | 96,95 % | 3,30 % | 9431 | 193,81 | 57,82 |

El número de muestras GPU fue 179, 178 y 179. El juego estuvo efectivamente limitado por carga elevada de la GPU en las tres condiciones. B mantiene el decoder trabajando; la optimización de reducción/suspensión de video minimizado sigue pendiente de T15.

### Reproducción y evidencia original

Desde la raíz del repositorio en Windows, usar `scripts/h1-t4-capture.ps1` con el ejecutable portable y el PID real de Enshrouded, `-Seconds 180 -Delay 10 -Elevated` para cada condición, usando nombres de muestra distintos. El script eleva exclusivamente PresentMon con UAC y toma la telemetría NVIDIA en un proceso separado. Procesar sus archivos con `scripts/h1-t4-summary.ps1 -FramesCsv <ruta> -WindowSeconds 60 -Windows 3`.

Los archivos crudos están en `%TEMP%/po-link-h1-t4`. Huellas SHA-256:

| Archivo | SHA-256 |
|---|---|
| `A-solo-frames.csv` | `d0446c5a07b621169f9f864c43cabfa493d7e71e9d663ab8af36a1d8bb5e7e98` |
| `B-minimizado-frames.csv` | `03f22100b3b1012d6734bdc490c26b39fc94dee0c3f7d796fa1e80b853f07f0a` |
| `C-visible-frames.csv` | `e8425d980c3700bd010f25540b97e8d257e19fc84750526bf7f4fe388f10bff2` |

## RTT de la red mixta

La muestra inicial de ICMP Windows–Omarchy antes de abrir Gliff dio cuatro respuestas, min 3 ms, promedio 4 ms, max 6 ms, sin pérdida. Durante la sesión activa, `ping -n 30 192.168.68.58` dio 30/30 respuestas, mínimo 1 ms, promedio 2 ms y máximo 14 ms, sin pérdida ICMP. Estos valores corresponden a RTT de red y no a la latencia completa de interacción ni a pérdidas de frames de video.

## Movimiento continuo sin juego

Cada intervalo se mide con los contadores acumulados `session.frames` y `present.shown` del JSON de Gliff, dividiendo sus incrementos por el tiempo transcurrido en Windows. El cliente estuvo visible y la animación GTK4 del host se ejecutó en el monitor headless. Se tomaron 61 muestras de estadísticas a intervalos de aproximadamente un segundo para los intervalos de un minuto. Las columnas de bitrate y decode son promedios de las muestras del indicador del cliente. Los valores no son una medición de FPS del compositor ni una medición física de fotones.

| Resolución real | Alimentación / perfil | Tiempo | FPS decodificadas | FPS presentadas | Bitrate medio | Decode medio | Errores |
|---|---|---:|---:|---:|---:|---:|---:|
| 1584×928 | Batería, power-saver (informado por usuario) | 61,06 s | 56,60 | 56,60 | 13,89 Mbps | 2,33 ms | 0 |
| 2984×1028 | Batería, power-saver | 61,05 s | 31,61 | 31,61 | 12,38 Mbps | 4,99 ms | 0 |
| 2984×1028 | Corriente; power-saver al inicio, cambio a performance por el usuario al final o inmediatamente después | 61,00 s | 55,78 | 55,78 | 21,68 Mbps | 5,01 ms | 0 |
| 2984×1028 | Corriente, performance confirmado antes y después | 61,05 s | 56,43 | 56,43 | 25,45 Mbps | 5,00 ms | 0 |
| 3392×1384 (maximizada) | Corriente, performance | 30,46 s | 18,58 | 18,58 | 7,19 Mbps | 7,63 ms | 0 |

En la prueba maximizada se decodificaron y presentaron 566 frames. El cliente redujo su límite adaptativo de 60 a 30 y luego a 15 FPS: 8 muestras con límite 30 y 23 con límite 15. La prueba se realizó con performance ya seleccionado. No se ha aislado la causa de la reducción adaptativa; pueden intervenir la cadena de captura, codificación, transporte y decodificación. La mejora observada al conectar la corriente a 2984×1028 tampoco permite separar el efecto de alimentación del perfil de energía.

Todos los modos se verificaron con `hyprctl -j monitors all` y el JSON del cliente. El host registró aproximadamente 60 llamadas de dibujo por segundo en las muestras ultrawide intermedias, mientras la ruta de video se mantuvo `GPU→GPU` a 4:4:4 con cap de 60 FPS. Al maximizar, el cap descendió a 30 y 15 FPS. El perfil y la alimentación tienen relevancia para la prueba: se observó una mejora considerable tras conectar la corriente y luego seleccionar performance. El intervalo de transición no permite atribuir causalidad individual a cada ajuste. La prueba estable de performance conserva un pequeño déficit respecto al objetivo de 60 FPS. El usuario indicó que mantiene la conexión mixta; no se probó el objetivo Ethernet.

## Resize durante sesión activa

Se llamó a `SetWindowPos` sobre la ventana Gliff sin interrumpir la sesión, y se consultó el monitor virtual real por IPC después de cada cambio. Se mantuvo la salida `gliff-1`, ID 1, escala 1, 60 Hz, mientras eDP-1 siguió habilitada. El JSON informa `sent_ms`, `applied_ms` y `first_picture_ms`; la detección por polling añade el retardo de publicación del archivo de estadísticas (aproximadamente un segundo). El viewport de Windows se alinea a dimensiones pares del encoder.

| Ventana exterior | Viewport | Modo de Hyprland y vista remota | Envío→aplicado | Envío→primera imagen | Límite superior desde `SetWindowPos` por polling |
|---|---|---|---:|---:|---:|
| 3000×1100 | 2984×1029 | 2984×1028 | 133 ms | 180 ms | 1315 ms |
| 900×1300 | 884×1229 | 884×1228 | 107 ms | 138 ms | 1335 ms |
| 1600×1000 | 1584×929 | 1584×928 | 110 ms | 152 ms | 1329 ms |
| 3000×1100 | 2984×1029 | 2984×1028 | 120 ms | 165 ms | 1229 ms |

Se observaron cero reconexiones y errores en los cambios. El campo rolling `stream` de la primera fila aún informaba 1584×928 al publicarse la estadística que ya confirmó el primer frame y vista nueva; la muestra sostenida posterior confirmó el video real a 2984×1028. Los tiempos internos envío→imagen cumplen holgadamente un segundo. El método de polling no permite aceptar por sí solo el objetivo completo desde finalizar el gesto de resize hasta la primera imagen visible (límite superior de 1,23–1,34 s, dependiente de la cadencia del JSON). T3 ya había comprobado la modificación real del modo durante una misma transmisión.

## Dependencias y licencias para la decisión

Versiones probadas: gliff-server 0.5.1-1, gliff-win 0.6.0, OpenSSH 10.6p2 en Omarchy y OpenSSH 10.6p2 de Git en Windows. El paquete Linux declara MIT y BSD-2-Clause. Sus dependencias instaladas incluyen Mesa/vulkan-radeon 26.3.1, libva 2.24.1, libdrm 2.4.134, Vulkan ICD loader 1.4.363, Wayland 1.26.0 y glibc 2.44. El cliente Windows usa Media Foundation/D3D11, OpenSSH y los crates de upstream `gliff-proto`, `gliff-transport`, `gliff-sw` fijados al commit `64fd0fec49f22a6effcedcc799ad7420045c8506` según su `NOTICE`. El proyecto y sus cambios se declaran MIT; el aviso incluye keycodemapdb BSD-3-Clause y OpenH264 / bindings BSD-2-Clause. Se inspeccionaron `LICENSE` y `NOTICE` de los paquetes nativos probados. Al distribuir Gliff o modificaciones deben conservarse los avisos y revisarse las obligaciones de sus dependencias.

OpenH264 está vinculado a ambos binarios; gliff-win declara que se compila desde fuente. La [licencia del código OpenH264](https://github.com/cisco/openh264/blob/master/LICENSE) es BSD-2-Clause. La [FAQ oficial de Cisco](https://www.openh264.org/faq.html) distingue esa licencia del código y las condiciones de su cobertura de patentes para módulos binarios distribuidos por Cisco. Por tanto, no se da por resuelta la autorización de distribución H.264 de un producto po-link que incluya binarios compilados por terceros. Queda pendiente revisar el inventario transitivo completo de dependencias, los avisos de distribución y la modalidad de empaquetado antes de H5/T19. Las pruebas privadas de viabilidad no adoptan ni redistribuyen estos binarios.

## Conexión, recuperación y decisión

Tres arranques consecutivos del cliente con la identidad SSH previamente vinculada, Sharp colour y resolución inicial 1440×900, sin juego y con la notebook conectada a corriente en performance. Se midió desde `Start-Process` hasta detectar una imagen presentada en las estadísticas mediante polling de 100 ms. Los tiempos de polling incluyen la cadencia de publicación del JSON.

| Intento | Primera imagen interna | Proceso→imagen confirmada por polling |
|---|---:|---:|
| 1 | 662 ms | 1328 ms |
| 2 | 689 ms | 1233 ms |
| 3 | 700 ms | 1230 ms |

Los tres arranques cumplen el objetivo de conexión vinculada en este entorno. Cada cliente terminó con `complete=true`, `end=bye` y `ssh_exit=0`. Finalizaron también la sesión de movimiento y sus servicios temporales. Se verificó el panel eDP-1 original activo y único, los workspaces ocupados originales, cinco hashes de configuración y estado de Omarchy, ausencia de errores de configuración y de procesos gliff-server. Se retiró exclusivamente la entrada temporal de workspace `gliff-1` tras comprobar que el resto coincidía con el estado previo. El perfil performance elegido manualmente por el usuario se conserva.

### Decisión provisional

Gliff se mantiene como candidato de H1. El impacto en Enshrouded de 1,11 % con la sesión visible cumple el umbral en la carga probada, y la conexión vinculada y el cambio real de modo están demostrados. El objetivo de 60 FPS no se alcanzó en movimiento continuo, especialmente al maximizar. La latencia total física de interacción requiere medición adecuada de extremo a extremo; los valores ICMP, decode y resize son insuficientes para aceptar los 30 ms. Falta acotar el tiempo completo desde el gesto hasta la imagen y comprobar los objetivos sobre Ethernet en ambos equipos. Las obligaciones de distribución H.264 siguen abiertas. T4 permanece en progreso, H1 pendiente de completar su aceptación y revisión independiente. Se requiere replantear la prueba de rendimiento y latencia con el usuario antes de decidir la adopción definitiva. Los objetivos SPEC se conservan.

## Investigación de la caída de FPS al maximizar

Base Git de este ensayo `fcc5c70acce848f11d2b6fdad633e686d44dce2d`, ambos repositorios limpios. Mismas versiones de Gliff, perfil Sharp colour 4:4:4 durante todas las pruebas, notebook conectada a corriente y performance, juego cerrado, misma animación GTK4. Se excluye la reducción de resolución o de muestreo de color como solución por decisión explícita del usuario. Se inició con Ethernet en Windows y Wi-Fi en Omarchy (5 GHz, 160 MHz, intensidad aproximada −51 dBm), y se mantuvo dicha ruta durante todo el barrido.

### Barrido de resoluciones en Wi-Fi

Se midieron etapas consecutivas de 40–60 s en la conexión existente, descartando los ocho primeros segundos de cada etapa para calcular FPS medios por incremento de los contadores. Se conservaron los cambios de cap registrados en el cliente. Las ventanas exterior y útil difieren por los bordes; el modo final se verificó en los logs y las estadísticas.

| Modo | Resolución real | FPS decodificadas/presentadas | Cap (FPS) | Bitrate medio | Decode medio | RTT ICMP medio |
|---|---|---:|---|---:|---:|---:|
| Ventana pequeña | 1584×928 | 58,09 | 60 | 15,43 Mbps | 2,39 ms | 1,56 ms |
| Ultrawide | 2984×1028 | 55,79 | 60 | 16,15 Mbps | 5,34 ms | 1,70 ms |
| Ventana grande | 3184×1228 | 48,13 | 60→30 | 19,72 Mbps | 6,21 ms | 10,32 ms |
| Ventana equivalente a maximizada | 3392×1384 | 48,90 | 60 | 35,57 Mbps | 7,93 ms | 1,93 ms |
| Maximizada | 3392×1384 | 29,15 | 60/30 | 9,73 Mbps | 7,64 ms | 1,58 ms |
| Ventana grande (retorno) | 3184×1228 | 29,09 | 60/30 | 10,92 Mbps | 6,06 ms | 1,65 ms |
| Ultrawide (retorno) | 2984×1028 | 54,92 | 60 | 29,07 Mbps | 5,05 ms | 1,54 ms |

Se repitió con un lanzador temporal del servidor y `RUST_LOG=info,gliff_server=debug`, sin alterar el binario ni sus parámetros de video. En las dos sesiones, los logs de cliente confirmaron Dual420 en todas las configuraciones y cero imágenes presentadas en 4:2:0, sin errores de decodificación. Durante la segunda sesión se observó la misma caída en ventana normal y maximizada. La animación del compositor reportó 60 dibujos/s. Los tiempos de codificación y escritura son las medianas y percentiles p95 de las trazas del servidor con carga de registro adicional; el uso Windows se midió mediante `nvidia-smi`.

| Modo | FPS | Cap | Bitrate | Encode p50/p95 | Decode medio | Escritura p50/p95 | GPU / decoder Windows medio |
|---|---:|---|---:|---:|---:|---:|---:|
| 2984×1028 | 46,48 | 60/30 | 12,62 Mbps | 11,63 / 13,64 ms | 4,46 ms | 0,10 / 0,26 ms | 4,89 / 5,07 % |
| 3392×1384 maximizada | 28,92 | 30 | 9,00 Mbps | 17,65 / 20,74 ms | 7,82 ms | 0,14 / 0,24 ms | 3,42 / 4,08 % |
| 3392×1384 en ventana | 28,95 | 30 | 9,15 Mbps | 17,62 / 20,68 ms | 7,81 ms | 0,14 / 0,24 ms | 4,76 / 4,03 % |

En la etapa maximizada con trazas, la GPU de Omarchy tuvo mediana de uso 44 %, p95 45 %, motor multimedia VCN mediana 48 %, p95 48 %, temperatura máxima 57 °C. RTT TCP mediana 1,83 ms, p95 4,40 ms y máximo 5,09 ms en esa etapa. El flujo SSH más voluminoso registró 3024 bytes retransmitidos sobre 66667124 bytes enviados (0,0045 %); el RTT ICMP medio fue 1,82 ms. En etapas grandes anteriores aparecieron picos TCP de hasta 119,45 ms. La carga media y los contadores de retransmisión no muestran saturación sostenida de ninguno de los equipos ni de la red durante el estado reducido, aunque no descartan ráfagas de congestión o esperas internas del hardware antes del descenso.

### Causa inmediata y límite de procesamiento

El [código de control de tasa de Gliff 0.5.1](https://raw.githubusercontent.com/omacom/gliff/v0.5.1/crates/gliff-server/src/rate.rs) elige el nivel según el caudal estimado de entrega, el número de píxeles, las dos corrientes de color y los FPS. Con el piso de 0,03 bits/píxel por corriente, margen de 0,85 y factor de bajada de 0,9, el umbral de caída de 60 FPS es 17,89 Mbps de caudal estimado a 3392×1384; la recuperación nominal a 60 requiere 24,85 Mbps por el margen adicional de 1,25. A 2984×1028 esos umbrales son 11,69 y 16,24 Mbps. El 20 de diciembre a las 12:28:30 UTC, Gliff configuró 3392×1384 a 60 FPS. Un ajuste `reason=Rate` redujo el objetivo a 18,10 Mbps, y a las 12:28:31 UTC el servidor registró `level=1 fps_cap=30 rate_mbit=16.65 delivered_fps=52.0`. El cliente confirmó el nuevo cap a esa misma resolución y Dual420. A 2984×1028 también se observó una bajada a 30 con estimación 7,46 Mbps y recuperación con 16,49 Mbps. Estos registros identifican al controlador adaptativo como causa inmediata del salto discreto. Su estimador mide acknowledgements de cuadros, por lo que la estimación depende de la cadena de procesamiento y transporte; el caudal efectivo Wi-Fi no se deduce directamente de ese contador. El algoritmo además incorpora histéresis, lo que explica que 3184×1228 rindiera distinto al volver desde la resolución máxima.

El [código de sesión de esa versión](https://raw.githubusercontent.com/omacom/gliff/v0.5.1/crates/gliff-server/src/session.rs) limita la cadencia según el tiempo suavizado de codificación con 10 % de margen. Los 17,65 ms medianos medidos al maximizar superan los 16,67 ms de un frame de 60 FPS. Aun con un cap de 60, estos tiempos implican un límite adicional de procesamiento, aproximadamente 51 FPS con ese tiempo representativo y margen, compatible con los 48,90 FPS medidos mientras el cap era 60. La telemetría de Windows y el decode medio de 7,8 ms apuntan a que el cliente dispone de margen. El medidor de RTT de cuadros del servidor incluye tiempo desde el comienzo de la codificación, a diferencia del RTT TCP/ICMP. No se ha demostrado que una modificación del estimador resuelva la caída sin afectar la latencia o la calidad.

Tras cerrar ambas sesiones se ejecutó `gliff-probe roundtrip --width W --height H --frames 120 --video gpu` en Linux, sin transporte de video, en modo Dual420. Los tres ensayos decodificaron 120/120 frames, PSNR RGB mínimo de 53,1–54,7 dB. Los FPS de este probe incluyen generación sintética, encode y decode en la misma GPU y comparación; solo se comparan los tiempos individuales de codificación con el presupuesto de frame.

| Resolución | Encode p50/p95 | Decode p50/p95 | FPS del roundtrip local |
|---|---:|---:|---:|
| 1584×928 | 4,92 / 5,50 ms | 2,63 / 4,59 ms | 49,8 |
| 2984×1028 | 8,86 / 11,97 ms | 4,41 / 11,03 ms | 25,3 |
| 3392×1384 | 13,29 / 16,87 ms | 8,26 / 15,11 ms | 16,5 |

El coste de codificación crece con la resolución incluso sin transmisión por red, y la ruta real presenta tiempos todavía mayores. Conservar 4:4:4 y analizar la ruta de captura/encoder y el estimador adaptativo tiene prioridad. Comparar las mismas condiciones sobre Ethernet permite medir cuánto de la caída corresponde a la red; aún no se puede atribuir toda la caída al Wi-Fi. La primera sesión y la sesión con trazas terminaron con `complete=true`, `end=bye`, `ssh_exit=0`. Se restauraron el panel físico, su DPMS inicial, los workspaces y cinco hashes de configuración/estado de Omarchy; se verificó que no quedó Gliff activo. Logs originales privados en `%TEMP%/po-link-h1-t4-fps` (Windows) y `/tmp/po-link-h1-t4-fps-lqGKQd` (Omarchy).

### Comparación Ethernet

El usuario conectó Omarchy por cable después de finalizar la serie mixta. La interfaz `enp195s0` negoció 1000 Mbit/s y recibió `192.168.68.59`; `192.168.68.58` continúa correspondiendo a Wi-Fi. Codex Omarchy agregó escucha SSH y excepción UFW por Ethernet manteniendo la restricción de origen `192.168.68.54`. Desde Windows se verificó la misma huella Ed25519 comunicada por el usuario en ambas direcciones y el rechazo sin clave. El stream Gliff utilizó `192.168.68.59:22` como extremo remoto TCP, con retorno al cliente por `enp195s0`; se registró carrier activo en todas las muestras. El procedimiento SSH está en [entorno-desarrollo.md](entorno-desarrollo.md) y [ssh-desarrollo.md](ssh-desarrollo.md).

Se mantuvieron las versiones, la animación sintética, corriente/performance, juego cerrado, Sharp colour y resoluciones reales de los ensayos anteriores. La primera conexión utilizó trazas del servidor como en la segunda serie Wi-Fi y etapas de 35, 70, 45 y 70 s, con ocho segundos iniciales descartados. Se realizó una segunda conexión independiente con el ejecutable habitual, sin activar trazas del servidor, y 70 s en modo maximizado. El cliente confirmó Dual420 en todas las configuraciones, cero imágenes 4:2:0 y cero errores de decode en ambas sesiones.

| Modo Ethernet | FPS decodificadas / presentadas | Cap | Bitrate medio | Decode medio | RTT ICMP medio |
|---|---:|---|---:|---:|---:|
| 2984×1028 | 48,17 / 48,17 | 60/30 | 13,31 Mbps | 4,54 ms | 0,07 ms |
| 3392×1384 maximizada | 23,42 / 23,40 | 30/60 | 6,24 Mbps | 7,83 ms | 0,08 ms |
| 3392×1384 en ventana | 20,09 / 20,09 | 60 | 7,01 Mbps | 6,64 ms | 0,19 ms |
| 3392×1384 maximizada (repetición) | 31,49 / 31,49 | 60 | 12,51 Mbps | 7,62 ms | 0,11 ms |
| 3392×1384 maximizada (sin trazas) | 30,08 / 30,08 | 60/30 | 9,78 Mbps | 5,57 ms | 0,00 ms |

El ping de Windows tiene resolución de milisegundos enteros, por lo que 0,00 ms de promedio representa respuestas de menos de 1 ms. Las cinco etapas tuvieron cero pérdidas ICMP. Tras cerrar la sesión con trazas, tres transferencias SSH independientes de 64 MiB desde `/dev/zero`, con compresión desactivada, recibiendo y contando todos los bytes en memoria sin guardarlos, dieron 731,14, 768,81 y 763,82 Mbps efectivos (incluye el arranque/autenticación SSH). Esta medición sintética y breve verifica capacidad de transferencia cifrada muy por encima de los bitrates del stream, sin medir la entrega interactiva de cada frame.

| Modo Ethernet, trazas | Encode p50/p95 | Escritura p50/p95 | GPU/decoder Windows medio | RTT TCP p50/p95 | Retransmisiones (bytes/enviados) |
|---|---:|---:|---:|---:|---:|
| 2984×1028 | 8,17 / 12,24 ms | 0,13 / 0,30 ms | 5,48 / 4,74 % | 0,42 / 0,53 ms | 6200 / 41629260 |
| 3392×1384 maximizada | 17,60 / 21,04 ms | 0,14 / 0,26 ms | 2,63 / 3,11 % | 0,48 / 5,76 ms | 584 / 48091832 |
| 3392×1384 en ventana | 17,53 / 17,86 ms | 0,18 / 0,29 ms | 3,57 / 2,92 % | 0,48 / 5,19 ms | 1508 / 33307496 |
| 3392×1384 maximizada (repetición) | 17,53 / 17,80 ms | 0,18 / 0,29 ms | 3,21 / 4,52 % | 0,44 / 0,83 ms | 5652 / 93936960 |

Durante la repetición maximizada, Omarchy registró GPU p50/p95 40/43 %, VCN 50/54 % y temperatura máxima de 54 °C. Las dos pruebas de Ethernet con 3392×1384 maximizado conservaron tiempos de codificación p50 de unos 17,5 ms similares al Wi-Fi. El servidor registró una bajada a 30 FPS incluso a 2984×1028, con tasa estimada de 11,57 Mbps y 57,0 FPS entregadas, y una recuperación a 60 cerca del final de la primera etapa maximizada, con tasa estimada de 29,96 Mbps y 10,5 FPS entregadas. Con cap 60, la repetición solo presentó 31,49 FPS, por lo que además del nivel discreto existe una limitación de cadencia efectiva que requiere instrumentar captura, pacing y ACK por separado. En la conexión normal, diez segundos después de solicitar 3392×1384, el cap descendió de 60 a 30 y se obtuvieron 30,08 FPS. Esto reproduce el problema sin el coste del registro detallado.

**Conclusión:** el cable reduce sensiblemente el RTT y ofrece margen de caudal, pero la caída de FPS persiste. La evidencia descarta la falta de ancho de banda sostenido de la red como explicación exclusiva. La codificación 4:4:4 en el host consume más del presupuesto temporal de 60 FPS a la resolución máxima, y el control de tasa basado en confirmaciones de frames introduce limitaciones adicionales. Para la siguiente investigación conviene instrumentar tiempos de captura, split, encode, entrega y ACK, y evaluar optimizaciones del pipeline y de la estimación de tasa en una versión de prueba de Gliff, con 4:4:4 y resolución nativa obligatorios. Todavía no se ha demostrado la viabilidad de 60 FPS ni adoptado cambios de motor.

Ambas sesiones finalizaron con `complete=true`, `end=bye`, `ssh_exit=0`; tras cada sesión se verificó el estado original de panel, DPMS, workspaces, cinco hashes de configuración/estado, ausencia del servidor Gliff y performance conservado. Evidencia privada en `%TEMP%/po-link-h1-t4-ethernet` y `/tmp/po-link-h1-t4-ethernet-rWDuzT`. El repositorio Windows conserva los resultados y la documentación SSH recibida de Omarchy; el repositorio Omarchy mantenía su edición local de `docs/ssh-desarrollo.md` en la misma base Git. T4 continúa en progreso y la revisión independiente H1 sigue pendiente.

Investigación posterior: se compiló Gliff 0.5.1 en un entorno aislado autorizado y se confirmó que ampliar el mínimo de datos en vuelo a cuatro cuadros permitió mantener 56,35–56,46 FPS a 3392×1384 4:4:4 sobre Ethernet. El método, las trazas de etapas, el parche diagnóstico y las limitaciones se encuentran en [h1-t4-optimizacion-gliff.md](h1-t4-optimizacion-gliff.md).

## Decisión final de viabilidad H1

El usuario autorizó el cierre de T4 y la actualización de [SPEC.md](../SPEC.md) tras revisar la evidencia de rendimiento, la viabilidad de los 30 ms y las alternativas. La decisión de motor para el desarrollo V1 es **Gliff**, sujeta a aprobación independiente de H1. El alcance de V1 sigue siendo escritorio interactivo de trabajo y desarrollo desde Windows; el objetivo de <30 ms de latencia se retomará al implementar gaming remoto. La aceptación V1 sobre Ethernet usa mediana de latencia total de interacción ≤90 ms en modo 30 FPS y ≤60 ms en modo 60 FPS. Se mantienen resolución nativa, calidad 4:4:4, mínimo de 30 FPS estables en movimiento, objetivo de rendimiento 60 FPS, conexión <5 s, resize <1 s e impacto en juego <5 %.

### Motor, versiones y reproducción

| Extremo | Variante evaluada que se selecciona para integración |
|---|---|
| Linux (Omarchy) | Gliff v0.5.1, upstream `fc8cb3bf7e940ac8820ca16efb3735c150283061`, VA-API con piso experimental de cuatro cuadros en vuelo, pacing por fase a 60 Hz y caps 30/60. Binario de confirmación SHA-256 `379d96bcbc92a134a0789ce661b214bfa54ea55d0479675b8e5b1178567c9cc8`. |
| Windows | gliff-win CI zero-copy D3D11, artefacto oficial 17234364590, commit `46fed40bce8c18294b7330fc767c084b2d0d33cb` con el mismo árbol Git que main `9c85ce5b76a267dcae13c233bf77ef9ccd9af15e`; SHA-256 exe `ac96017fef030026be06637af8fbd493fe2d1bb1f656e83aa4d46ba0f8b746f6`. Artefacto experimental sin firma validado por digest publicado y autorizado para pruebas privadas. |
| Transporte y gráficos | SSH autenticado con clave e identidad verificada durante la POC, Dual420 (recombinación 4:4:4), resolución real y selección de cadencia. Seguridad y flujo de vinculación de la aplicación se integrarán durante H2. |

La [optimización Gliff](h1-t4-optimizacion-gliff.md) contiene comandos, hashes, medidas y límites. Reproducción experimental en la copia aislada de fuente, en orden, mediante [parche de diagnóstico](experiments/gliff-v0.5.1-t4-diagnostics.patch) (aplicar con `git apply --unidiff-zero`), [instrumentación de latencia](experiments/gliff-v0.5.1-t4-latency-instrumentation.patch) y [pacing](experiments/gliff-v0.5.1-t4-pacing.patch). Para la confirmación se usó logging info, fase activa, piso 4, VA-API, captura sin solapamiento, salida virtual 60 Hz. El manifiesto de dependencias Linux está en [inventario](h1-t4-gliff-server-dependencies.txt). SHA-256 del parche de pacing definitivo `c06b0e72ee858454a1ec9eaa0ed1d5db66cc11f043b479d60d55165fdd2a26f8`. Las 49 pruebas del paquete servidor pasaron con cargo test offline release. Los binarios instalados, las configuraciones originales y el escritorio fueron verificados después de las sesiones.

### Evidencia de viabilidad y límites de aceptación

| Criterio V1 | Resultado observado | Alcance de evidencia / comprobación pendiente |
|---|---|---|
| Sesión original y recuperación | T1/T2/T3, salida virtual, workspaces y panel restaurados, hashes verificados, tapa probada con inhibidor temporal | Integrar y validar ante fallos en H4. |
| Conexión vinculada <5 s | Tres arranques confirmados ~1,23–1,33 s | Repetir mediante flujo autenticado de la aplicación H2. |
| Resolución dinámica y adaptación <1 s | Cambio nativo en una sesión; resize Win32 de prueba 307–328 ms hasta cambio visible | Gesto manual, DPI, formatos y mapeo en T11. |
| Resolución nativa y 4:4:4 | 3392×1384, Dual420, cero cuadros 4:2:0 y errores en las series de confirmación | Revalidar en T9/T18/T20 con la app. |
| Cadencia objetivo 30/60 | 29,997 y 59,892 FPS en etapas de 82,3/81,6 s, con software de medición; un ensayo corto dio 30,000 FPS | Cadencia estable exacta de mínimo 30 y estabilidad prolongada por verificar con la integración. |
| Latencia V1 por modo | Mediana 83,94 ms a 30 y 51,12 ms a 60, p95 101,37/62,76 ms; 25/25 entradas confirmadas por modo, ninguna por debajo de 30 ms | Dentro de medianas revisadas en medición software de entrada sintética a cambio de píxel vía GetPixel. Medición física y repetición con app pendientes (T10/T20). |
| RTT separado | ICMP Ethernet 0,00–0,19 ms medio, cero pérdidas en las series registradas | RTT es métrica de red; medir aparte en la app. |
| Impacto en juego <5 % | CI zero-copy antes del nuevo pacing, 90 s por condición y referencias intercaladas: cap 30 minimizado/visible 1,07/1,50 %, cap 60 0,79/1,51 %, comparador conservador mayor línea base adyacente | Repetir 180 s por condición con pacing final y política de minimización integrada (T15/T20). |

### Contraste con Sunshine/Moonlight

La investigación documental posterior mostró oportunidades de optimización aplicables a Gliff. Sunshine contempla [captura KMS sincronizada con VBlank](https://docs.lizardbyte.dev/projects/sunshine/master/md_docs_2configuration.html#kms_vblank_capture) de forma experimental y opciones de encoder de baja latencia; Moonlight [distingue las métricas internas de la interacción física](https://github.com/moonlight-stream/moonlight-docs/wiki/Frequently-Asked-Questions#what-do-the-numbers-mean-in-the-on-screen-connection-statistics) y mantiene colas acotadas. Un [benchmark de escritorio Linux/Wayland con Intel UHD 770](https://linuxgpu.eu/en/blog/cloud-linux-desktop-gpu-sunshine-moonlight/) publicó ~8–11 ms de procesamiento del servidor a 1080p60. Ese tiempo no incluye toda la interacción. En Sunshine, [el encoder VA-API necesita perfiles 4:4:4 de hardware según códec](https://github.com/LizardByte/Sunshine/blob/master/src/platform/linux/vaapi.cpp); la alternativa [4:4:4 recombinada sigue discutida upstream](https://github.com/moonlight-stream/moonlight-qt/issues/1671). No se encontró una medición comparable que demostrara <30 ms de interacción total a resolución nativa 3392×1384 4:4:4 en nuestro hardware y ambos modos. Gliff ya demostró recombinación 4:4:4 y resize real durante sesión. Sunshine/Moonlight permanece como alternativa a considerar para gaming remoto e inverso; no se realizaron pruebas nuevas ni se instaló Sunshine en Omarchy para este contraste.

### Pendientes y revisión independiente

El cierre de T4 formaliza la decisión de viabilidad y sus limitaciones conocidas. H1 queda pendiente de revisión independiente. El reviewer deberá evaluar captura/encoder, resize y gestión de salida, recuperación, metodología de medición, selección de arquitectura y versiones experimentales y obligaciones de distribución. La evidencia de licencias MIT/BSD de los componentes y el inventario Linux registrados permiten evaluar la integración privada; se deben resolver la modalidad de distribución H.264/OpenH264, inventario Windows transitivo y avisos antes de T19 y el reviewer debe determinar si hay impedimentos para continuar. La aceptación íntegra del producto se comprobará durante las tareas de integración y T20. El desarrollo de H2 se habilitará con dictamen APPROVED de H1 o autorización explícita del usuario para omitir la revisión. Las referencias y ubicaciones de logs privados (fuera de Git) están en los informes respectivos de T1–T4. Para revisión reproducible, ambos clones deben apuntar al commit final de esta decisión.
