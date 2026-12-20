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

### Próxima investigación de FPS (pendiente)

Mantener la notebook conectada a corriente, performance, una misma animación y el juego cerrado. Repetir 60 s por tamaño (1584×928, 2984×1028, tamaños intermedios y 3392×1384), en orden ascendente y descendente. Comparar el tamaño maximizado con un tamaño equivalente en ventana para distinguir resolución de presentación. Registrar por segundo el cap, FPS capturadas/decodificadas/presentadas cuando estén disponibles, bitrate, tiempos de codificación/decodificación, carga y temperatura de CPU/GPU en ambos equipos, y RTT/pérdida. Correlacionar el instante del descenso de FPS con los logs de Gliff y su mecanismo de adaptación. Repetir a igual resolución con Single420 frente a Dual420 como prueba diagnóstica, conservando Sharp colour como configuración de referencia. Con esos resultados evaluar por separado límites de captura/codificación, transporte Wi-Fi y decodificación/presentación. La comparación sobre Ethernet queda pendiente hasta que esté disponible. No cambiar objetivos ni configuración persistente por estos ensayos.
