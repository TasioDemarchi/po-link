# H4 · T15 — Minimización y reanudación

Fecha 2026-12-21. Base Git de la tarea `a130dee6f17e17475635a04ad649994e6f7a8868`, ambos clones limpios y sincronizados al iniciar. Omarchy 4.6.1, Hyprland 0.57.2, Radeon 840M, Rust/Cargo 1.100.1. Windows build 26300, RTX 5070 Ti, SDK .NET 10.0.405, Rust/Cargo 1.99.1, NASM 3.02 y Visual Studio Build Tools 2022 17.14.47. Prueba conjunta con Ethernet (`192.168.68.59` → `192.168.68.54`). El usuario autorizó ejecutar ahora las pruebas de ventanas y diferir la comparativa de Enshrouded.

## Implementación

Se conserva el protocolo Gliff fijado por H1 y se utiliza una característica de control opcional, `viewport-pause`, confirmada en el saludo cuando ambos extremos la admiten. El cliente envía un `Resize` de viewport cero cuando Win32 indica minimización. El servidor suspende nuevos pedidos de captura y codificación, descarta imágenes pendientes, libera las entradas y bloquea tecla/puntero durante la pausa. Se conserva la salida virtual, sus workspaces, la sesión TLS, el tamaño y el perfil de video. Los frames que ya estaban en tránsito pueden terminar de drenar. Ping/Pong y lógica de cierre/revocación siguen disponibles, así como la excepción de tapa de T14 mientras corresponda a una sesión interactiva activa.

Al restaurar la ventana, el cliente envía el último viewport positivo (aunque coincida con el previo) y el servidor retoma captura con recaptura y keyframe, manteniendo geometría, VA-API/Dual420 y cap de 30/60 seleccionado. Cambios de tamaño posteriores conservan el mecanismo T11. El cliente deja de presentar y de esperar el swap chain durante la minimización y elimina cualquier intento de resync por falta de cuadros durante una pausa deliberada. Al minimizar, libera captura/inputs y trata `IsIconic` como pérdida de foco en el chequeo nativo que también usa el hook. El grab vuelve únicamente con foco real. Se agrega el indicador `sessions[].video_paused` a estadísticas (pausa negociada solicitada, con verificación efectiva por contadores y logs del host). Con un par anterior sin la característica no se envía el viewport cero.

Aplicar los [parches Linux](../apps/video-engine/patches/gliff-v0.5.1-minimize.patch) y [Windows](../apps/video-engine/patches/gliff-win-v0.6.0-minimize.patch) después de T14/H3 respectivamente, según el [README del motor](../apps/video-engine/README.md). El protocolo de control de po-link conserva autenticación y exclusión de sesión; la extensión negociada se describe en [contrato v1](../protocol/v1/connection.md). La lógica de energía, bloqueo manual e idle de T14 permanece vigente durante una pausa.

## Validación local y conjunta

- Gliff Linux upstream `fc8cb3bf7e940ac8820ca16efb3735c150283061`, parches T9–T14 y T15. `cargo build --offline --locked --release -p gliff-server` exitoso. `cargo test --offline --locked --release -p gliff-server -p hypr-capture -p hypr-input`: 49+23+22 pruebas aprobadas; host build/fmt/Clippy/6 pruebas, y las 41 comprobaciones de seguridad TLS T7/T9/T10 aprobadas al finalizar.
- Se preparó un probe Gliff temporal basado en el mismo upstream, que anuncia `viewport-pause`, solicita pausa al segundo 4 y reanudación al segundo 9, y decodifica por GPU desde una conexión TLS auténtica del host aislado por el relay de T13. En caps 30 y 60, 1440×900, cero frames entre 5 y 8,5 s de cada prueba; keyframe reanudado a 9019,2 y 9020,9 ms (aprox. 17 y 19 ms desde el envío), respectivamente. Logs del servidor confirmaron el mismo `frame_id` durante cada pausa, resolución y Dual420 después, con cap objetivo conservado. Las tres ventanas reales se restauraron en cada sesión. Muestras privadas `/tmp/po-link-t15-local-dir` (contiene ruta del ensayo), `probe.log` y CSV; ensayo corto de escritorio parcialmente estático, no benchmark de FPS de movimiento.
- Windows upstream `46fed40bce8c18294b7330fc767c084b2d0d33cb`, dependencias fijadas de H1, H3 y parche T15. Se transfirieron fuentes por SSH de Windows hacia Omarchy con hash verificado, a `D:\dev\po-link-t15-build`, manteniendo el clon Windows original limpio. `cargo +1.99.1 build --release --locked --offline -p gliff-windows` y `cargo +1.99.1 test --locked --offline -p gliff-windows` nativos exitosos, 1343 pruebas de biblioteca y 35 de integración (incluidas invariantes). La herramienta Clippy no está instalada en ese toolchain Windows; no se instaló componente adicional. Tres builds .NET nativos (WPF, puente y comprobador de vínculo) sin errores ni advertencias. SHA-256 del Gliff Windows final `75058aba93cb5bc1f65243b1272a610c311d3aa83875fc5a8db584418e57ba10`, Gliff Linux `21fb1deb0c1b61e19bc0caa2441b2d671ba103290ea5bce4c275ad4f1b28a3a6`.
- Se autorizó un vínculo aislado con DPAPI usando `tests/integration/t7-windows --t15-pair` y consentimiento de un solo uso por stdin, pin fijado, sin exponer tokens ni códigos. Se ejecutó [comprobador nativo Windows](../tests/integration/t15-minimize-windows.ps1) mediante tarea temporal interactiva del usuario con WPF y puente reales, salida virtual T13, política T14, timer independiente que detiene primero el host y restaura la salida, y patrón GTK de movimiento H1. La primera ejecución detectó un error de sintaxis PowerShell y se corrigió. En ejecuciones siguientes el video ya quedaba pausado, pero la segunda minimización podía conservar el grab debido al estado Win32 de foco. Se verificó la evidencia (frames inmóviles, grab verdadero), se añadió `IsIconic` al chequeo de foco y pérdida explícita de captura/inputs en la minimización y se repitieron build, pruebas y ensayo completo.

### Ensayo final Windows

| Cap | Ciclo | Frames recibidos antes/después de la muestra de 5 s minimizada | Presentaciones antes/después | FPS recibidos/presentados minimizado | RTT de muestra | Reanudación |
|---|---:|---|---|---|---|---|
| 30 | 1 | 132 / 132 | 132 / 132 | 0 / 0 | 2,90 ms | Mismo ID, 1440×878, cap 30 |
| 30 | 2 | 223 / 223 | 222 / 222 | 0 / 0 | 2,23 ms | Mismo ID, 1440×878, cap 30 |
| 60 | 1 | 310 / 310 | 309 / 309 | 0 / 0 | 2,49 ms | Mismo ID, 1440×878, cap 60 |
| 60 | 2 | 490 / 490 | 489 / 489 | 0 / 0 | 2,13 ms | Mismo ID, 1440×878, cap 60 |

Grab local desactivado, cero teclas/botones retenidos y cero reconexiones durante las cuatro pausas. El servidor confirmó Dual420 en las cuatro reanudaciones y el cliente GPU→GPU, sin cambio de stream/view. Cierre limpio de los dos renderizadores: 313/313 y 668/668 frames recibidos/presentados, cero errores de decode/drain o slots perdidos. Últimas muestras activas 30,02 y 60,02 FPS; los intervalos de reanudación contienen parte de la pausa y no se interpretan como FPS sostenidos. El log Linux confirmó `frame_id` constante por pausa y salida virtual mantenida hasta desconectar. Evidencia nativa privada Windows `D:\dev\po-link-t15-build\evidence\` (JSON antes/pausa/después/final y `run.log` con cuatro PASS; intentos previos conservados en subdirectorios), logs Linux `journalctl --user -u po-link-t15-windows-final.service`.

### Recuperación y pendiente

Revocación del vínculo temporal por `--t15-revoke` con validación de huella, DPAPI eliminado; WPF, renderer, puente y tarea temporal retirados. Omarchy: patrón sintético cerrado, identidades/PIDs y workspaces de las tres aplicaciones originales, panel único 2880×1800 a 60.001 Hz, escala 2, workspace 2 y cinco hashes de configuración iguales a la línea base. Snapshot/concesión de tapa ausentes, inhibidores anteriores restaurados, servicios y temporizadores retirados, puertos 48126/48127 libres. Windows conserva el clon limpio en la base T15; fuentes nuevas en Omarchy sin commit. Excepción UFW temporal Ethernet añadida y retirada por el usuario. Tras confirmarse la retirada, se verificó desde Windows que la conexión TCP a 192.168.68.59:48127 volvió a estar bloqueada mientras una instancia local aislada escuchaba en ese puerto; después se detuvo la instancia y ambos puertos quedaron libres.

La comparativa del juego se difirió inicialmente por decisión del usuario y se reanudó al confirmar disponibilidad de Windows.

## Benchmark Enshrouded

El usuario confirmó la misma escena exigente de H1, cámara fija y ajustes 3440×1440, DLSS Calidad, sin generación de cuadros durante las cinco condiciones. RTX 5070 Ti, driver 621.47, monitor 165 Hz, notebook conectada a corriente y perfil performance, Ethernet. Mismos binarios T15 documentados arriba. Línea base sin host activo; condiciones con sesión TLS WPF/puente reales, patrón GTK de movimiento H1 y viewport de video 1584×928. PresentMon 2.6.1 portable (SHA-256 `809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a`, firma Authenticode Intel Corporation válida). Se reutilizaron [captura H1](../scripts/h1-t4-capture.ps1) y resumen H1, y se añadió [orquestación T15](../tests/integration/t15-enshrouded.ps1). El script de captura comprueba foco del juego al comienzo y al final y, cuando corresponde, visibilidad de la ventana po-link mediante WindowFromPoint.

Cada condición consta de 10 s de estabilización y una captura de 180 s dividida en tres ventanas consecutivas de 60 s. Se compara la mediana de los tres FPS medios y se registra la mediana de los 1 % low y p99. Mismo PID 12500 y swapchain 0x000001FF989CA530 en todas las condiciones; cero frames de otras cadenas, modo Hardware Composed: Independent Flip, SyncInterval 1. La primera captura visible a 60 FPS se invalidó por cambio de foco confirmado por el usuario y se repitió completa con sesión nueva y mismas condiciones; se utiliza exclusivamente la repetición válida.

| Condición | FPS medios por ventana | Mediana FPS | Pérdida vs base | 1 % low mediano (FPS) | p99 mediano (ms) | Dropped | Decoder GPU medio |
|---|---|---:|---:|---:|---:|---:|---:|
| Sin sesión | 80,95 / 79,78 / 80,54 | 80,54 | 0 % | 54,74 | 18,24 | 0 | 0 % |
| Minimizada 30 | 83,84 / 83,98 / 83,78 | 83,84 | −4,10 % | 54,92 | 18,15 | 0 | 0 % |
| Visible 30 | 83,07 / 82,71 / 82,48 | 82,71 | −2,69 % | 54,07 | 18,21 | 0 | 1,525 % |
| Minimizada 60 | 83,36 / 82,99 / 83,28 | 83,28 | −3,40 % | 54,84 | 18,19 | 0 | 0 % |
| Visible 60 (repetición) | 80,20 / 80,67 / 80,83 | 80,67 | −0,16 % | 54,63 | 18,24 | 0 | 3,028 % |

Pérdida relativa = 100 × (FPS base − FPS condición) / FPS base. Las cuatro condiciones cumplen el objetivo de pérdida inferior al 5 %. Los valores negativos reflejan la variación observada entre intervalos sucesivos de juego, sin atribuir una mejora causal a po-link. La utilización media de GPU del juego estuvo entre 97,0 y 97,8 %, con temperatura media entre 59,4 y 59,8 °C. Cada condición tiene 179 muestras de nvidia-smi.

| Condición con sesión | Intervalo de video (s) | Cuadros recibidos / presentados | FPS de última muestra | RTT (ms) |
|---|---:|---:|---:|---:|
| Minimizada 30 | 190,76 | 0 / 0 | 0 | 1,84 |
| Visible 30 | 190,64 | 5715 / 5715 | 30,11 | 4,08 |
| Minimizada 60 | 190,67 | 0 / 0 | 0 | 2,34 |
| Visible 60 | 190,77 | 11429 / 11428 | 59,90 | 1,97 |

Pausa negociada confirmada durante ambos intervalos minimizados. Dual420 y GPU→GPU confirmados en las sesiones visibles, cero errores de decode/drain, slots perdidos, reconexiones y teclas/botones retenidos; grab desactivado mientras el juego tiene foco. Estadísticas finales completas de las sesiones aceptadas: 5978/5978 y 11981/11980 recibidos/presentados, todos los frames recibidos reconocidos, cero errores y slots perdidos. Una presentación menos en cierre a 60 FPS. La prueba usa ventanas temporales consecutivas y una sola línea base; T20 conserva la validación integral de rendimiento y resolución máxima.

Evidencia privada Windows `D:\dev\po-link-t15-build\benchmark\` (CSV PresentMon/nvidia-smi, JSON y logs; subdirectorio `retry-visible-60` con repetición válida). Resumen estructurado en Omarchy `/tmp/po-link-t15-benchmark-QIQ7nx/summary.json`. Se armó recuperación local independiente antes de iniciar el escritorio virtual. Al concluir se revocó el vínculo, retiró DPAPI y las tres tareas temporales; no quedaron procesos de medición, WPF, puente ni renderer, y el PID del juego siguió activo. En Omarchy se comprobó panel original, tres ventanas originales con mismos PIDs/IDs/workspaces, cinco hashes de configuración, inhibidores originales y ausencia de unidades temporales. Retirada de excepción UFW temporal confirmada por el usuario; una escucha aislada en 48127 quedó inaccesible desde Windows y, tras detenerla, ambos puertos 48126/48127 quedaron libres.

**T15 completada.** Implementación, pruebas de ventanas y benchmark validados. T16 pendiente. Sin commit ni push.
