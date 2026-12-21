# H3 · T11 — Resize (evidencia parcial)

2026-12-20. Base común `05f9019f74c9667e93b71d4382c34c7a24d95d42`, ambos clones limpios al comenzar. SSH estricto en ambas direcciones verificado. Omarchy 4.6.1, Hyprland 0.57.2, Rust/Cargo 1.100.1; Windows build 26300, SDK .NET 10.0.405, Runtime 10.0.16, Rust/Cargo 1.99.1 para Gliff. Ethernet 192.168.68.59 → 192.168.68.54. Notebook en batería durante la matriz (AC online=0, Discharging). Usuario pidió pausar para jugar; T11 sigue en progreso.

## Implementación y compilación

Se conserva el resize nativo del motor, `WM_EXITSIZEMOVE` y espera de 200 ms para los cambios fuera del gesto. El [parche Linux](../apps/video-engine/patches/gliff-v0.5.1-resize.patch) exige confirmar modo y escala antes de actualizar la geometría, y verifica el modo anterior y vuelve a aplicar los parámetros de rate control si el encoder rechaza la resolución. El [parche Windows](../apps/video-engine/patches/gliff-win-v0.6.0-resize.patch) evita ajustar fraccionalmente una imagen nativa cuando un viaje de píxeles físicos a DIPs y de vuelta introduce un error de punto flotante. Regresión de muestreo entero en 120/144/168/192/216 DPI, además de pruebas existentes de coordenadas. Se conservan límites y alineaciones descritos en el [README del motor](../apps/video-engine/README.md). No se modificaron contratos, TLS, DPAPI, entradas, cursor, pacing ni lockfiles.

Ambos parches pasan `git apply --check` sobre T10. Linux Gliff `cargo build --offline --locked --release -p gliff-server` y `cargo test --offline --locked --release -p gliff-server -p hypr-input -p hypr-capture` exitosos (49 + 22 + 23 pruebas), reutilizando `CARGO_HOME=/tmp/po-link-h1-t4-opt-hIriSq/cargo-home` y `CARGO_TARGET_DIR=/tmp/po-link-h1-t4-opt-hIriSq/target`. Host Rust build/fmt/Clippy y seis pruebas exitosos (sockets probados nativamente fuera del sandbox). Windows Gliff `cargo +1.99.1 build --release --locked --offline -p gliff-windows` y `cargo +1.99.1 test --locked --offline -p gliff-windows`: 1332 pruebas de biblioteca y todas las de integración, incluidas invariantes. El primer build pasó pero la invariancia de comentarios falló; se ajustó el comentario y se recompiló/probó satisfactoriamente. WPF y puente restore/build sin errores ni advertencias, `dotnet test --no-build` código 0 sin proyecto de tests unitarios; comprobador H2 compilado con cero errores/advertencias.

| Artefacto | SHA-256 |
|---|---|
| Parche Linux | `88f202de584f9d85546470c6ba588f02e80c0cd2144bf2702308d3c5a2d3e504` |
| Parche Windows | `3db111fa5de81b521bcb7c04a271a336c960f854d4f29501c42532c255c167fe` |
| Gliff Linux | `d9a8c1ce804a5f0ef2b97b270dacbdc2a7b16358552fe4b7c88e04c41c9f4644` |
| Host | `614cef7f04a2b59155106f3eb27122634032d2cc958d95fe8a1e4217090c2765` |
| Gliff Windows | `d0809073e7ccca27f3f894f701c63bfbe0be560857caf4ef50ce537054dce696` |
| WPF DLL | `2552aa05ff62ab8ff4036b2d6ca05590d01ab05ffeec542de9f2bd332598869b` |
| Puente DLL | `046048d2f91a27492c405e773eb7ee366747579669be9a38b0280093cc2fd4ed` |

## Seguridad, matriz nativa y resultados

Regresiones H2 (21) y T9/T10 (10 por modalidad) aprobadas en unidad aislada. La búsqueda manual WPF no llegó a autorizar en TCP/48126; TCP/48127 estaba accesible desde Windows. Se usó el comprobador H2 `--review-recover` con consentimiento local por stdin, pin TLS 1.3, token y DPAPI, que confirmó recuperación del vínculo persistido. WPF abrió ambas sesiones con esa credencial. La primera prueba de resize 1600×900 a 30 FPS dio 157 ms desde envío a primera presentación; se abortó el clic por falta de foco. Se repitió verificando PID de foco y receptor del clic. El comprobador [Windows](../tests/integration/t11-resize-windows.ps1) simula el camino modal de un gesto mediante mensajes Win32 de entrada/salida de size-move y `SetWindowPos`; el objetivo [GTK4](../tests/integration/t11-resize-target.py) muestra texto sintético de varios colores y animación. El controlador Omarchy verifica dimensiones de `hyprctl -j monitors all`, stream/vista, cap, geometría de ventana y eventos del objetivo; marca `<fps>-<índice>-click.ready` y `<fps>-<índice>-sample.done` por SSH. Los JSON privados se conservan en `/tmp/po-link-t11-validation` y `%TEMP%/po-link-t11-validation` (Windows). En dos sesiones, siete cambios seguidos por cap, 14 de 14 resoluciones nativas exactas en modo Hyprland, vista y stream. Windows 96 DPI, Hyprland escala 1.

| Resolución | 30 FPS, ms | FPS muestra | 60 FPS, ms | FPS muestra |
|---|---:|---:|---:|---:|
| 1600×900 | 141 | 29,99 | 169 | 59,85 |
| 2980×1020 | 151 | 29,54 | 147 | 40,50 |
| 880×1220 | 149 | 30,53 | 170 | 59,85 |
| 1200×800 | 144 | 29,93 | 148 | 59,67 |
| 2980×1020 | 156 | 29,95 | 165 | 30,04 |
| 880×1220 | 168 | 29,95 | 155 | 59,99 |
| 1600×900 | 157 | 29,98 | 146 | 60,37 |

Tiempos del reloj monotónico de Gliff desde envío de Resize a primer cuadro presentado, al terminar el camino modal simulado; no se midió gesto físico, maximización ni Snap. Las muestras FPS son intervalos del contador de Gliff (aproximadamente 1–2 segundos), tomados tras una espera de 4 s; no representan una medición sostenida de mínimo exacto. En batería la cadencia ultrawide a 60 no alcanza 60 FPS aunque el cap configurado fue 60 (repetir con corriente/performance). A 30/60, 1602/3004 cuadros decodificados, 1602/2986 presentados; 0/17 drops de slot, cero errores de decode/drain, cero DeviceLost, cero reconexiones, ambos cierres `complete=true`, `end=bye`, salida puente 0. Ruta GPU→GPU. Se recibieron tres clics a 30 FPS con error máximo de 1 px por eje (1600×900) y 0 px en ultrawide/vertical, y uno a 60 FPS (1200×800, 0 px). En diez etapas faltó confirmación de clic (nueve omitidos por foco/receptor y uno no recibió evento GTK); quedan pendientes repetición completa de coordenadas, DPI fraccional en Windows nativo, cursor único, extracción de logs de Dual420/4:4:4 y confirmación visual de nitidez durante movimiento, máximo nativo y gesto real.

## Pausa y recuperación

El usuario pidió detener para jugar al finalizar las dos series. Se revocó el vínculo de prueba, se retiró la tarea interactiva y se comprobó ausencia de DPAPI, ambos clones sin cambios remotos. Panel eDP-1 único, 2880×1800 escala 2 y DPMS activo; cuatro workspaces originales ocupados con mismos conteos. Se retiraron exclusivamente dos entradas de merge temporales `gliff-1` cuyo borrado coincidía con los hashes iniciales; cinco hashes verificados. Unidad y temporizador inactivos, puertos 48126/48127 libres. No consta retiro de regla UFW temporal, comprobar al retomar. Sin commit ni push. Próximo paso: disponer de Windows libre y notebook con corriente, completar la prueba de los criterios pendientes en los mismos binarios o en los corregidos si surgieran hallazgos. H3 permanece en progreso y T12 pendiente.

## Reanudación con corriente y validación nativa (2026-12-20)

Se mantuvieron los mismos binarios y parches, base Git y herramientas. El usuario conectó la notebook (AC online=1, perfil performance) y liberó Windows. Segunda vinculación aislada por consentimiento local, TLS 1.3 y recuperación DPAPI H2, acceso Ethernet. El comprobador evolucionó para arrastrar físicamente la esquina inferior derecha (hit test Win32 HTBOTTOMRIGHT y eventos reales de puntero), maximizar con ShowWindow, esperar el modo Hyprland y confirmar el receptor de los clics. El método de medición usa el reloj monotónico del renderer; el envío ocurre al salir del gesto. Para maximización se mide además desde el inicio de la etapa de resize, incluyendo el settle de 200 ms. Cadencia efectiva calculada a partir de diferencia de cuadros presentados y tiempos monotónicos del contador en aproximadamente 10 s por etapa (5 s a 125 %). Artefactos privados en `/tmp/po-link-t11-resume` y `/tmp/po-link-t11-dpi`, y sus directorios `%TEMP%` equivalentes de Windows.

### Matriz Windows 100 % / Hyprland escala 1

| Resolución stream/vista/modo | Resize 30, ms | FPS 30 | Resize 60, ms | FPS 60 |
|---|---:|---:|---:|---:|
| 1600×900 | 87 | 30,003 | 83 | 60,018 |
| 2980×1020 | 89 | 30,055 | 101 | 59,849 |
| 880×1220 | 98 | 29,991 | 89 | 60,012 |
| 1200×800 | 78 | 29,997 | 85 | 59,942 |
| 2980×1020 | 99 | 30,046 | 108 | 60,064 |
| 880×1220 | 89 | 30,006 | 88 | 60,052 |
| 1600×900 | 80 | 29,994 | 77 | 59,994 |
| Maximizada 3392×1384 | 105 | 30,006 | 110 | 49,995 |

16/16 cambios reales y 16/16 clics exactos (0 px de error). Cliente maximizado 3392×1385, stream 3392×1384 por alineación par; adaptación completa 307 ms a 30 FPS y 311 ms a 60 FPS. Caps conservados; el perfil performance recuperó la cadencia ultrawide de 60 FPS con corriente. A resolución máxima, la cadencia 60 medida durante 10 s quedó aproximadamente en 50 FPS; el objetivo 60 sostenido a esa resolución requiere nueva medición de rendimiento T20. El ensayo adicional de 45 s expiró en el controlador SSH y no aportó una métrica válida. No se acredita el mínimo exacto de 30,000 FPS para cualquier intervalo debido a variación de fase del contador. El producto conserva ambas opciones y el pacing aprobado. Sesiones 30/60: 4016/7757 decodificados, 4016/7738 presentados, 0/19 drops de slot, cero errores decode/drain/DeviceLost y cero reconexiones, cierre `bye`, `complete=true`, puente salida 0 ambas. Las 55 ventanas del log de color registraron 11773 cuadros 4:4:4 (contadores de log por intervalos) y cero cuadros 4:2:0; 22/22 StreamConfig Dual420, Media Foundation/D3D11 GPU zero-copy RTX 5070 Ti. El usuario confirmó que el texto sintético en movimiento era nítido. Inspección de dos recortes privados exclusivamente del objetivo maximizado, a 30 y 60, confirmó texto blanco, rojo, verde y azul legible, sin deformación visible. No se almacenan capturas en Git.

### Matriz DPI nativo 125 %

El usuario cambió temporalmente la escala nativa de Windows a 125 % (DPI 120), conservando resolución física. La salida real Hyprland pasó a escala 1,25 (`scale_milli=1250`); los clics fuera del centro se calcularon desde píxeles físicos y offset lógico del target GTK. El stream y la vista coincidieron con las dimensiones físicas pedidas, alineadas al numerador de 5/4 (múltiplos de 10 px). Siete gestos reales a cap 60 en una sesión sin reconexión.

| Resolución | Resize, ms | Error lógico del clic (x,y) | FPS efectivos |
|---|---:|---|---:|
| 1600×900 | 83 | (+0,2; +0,4) | 60,164 |
| 2980×1020 | 97 | (−0,2; −0,4) | 59,972 |
| 880×1220 | 88 | (−0,4; −0,2) | 60,008 |
| 1200×800 | 91 | (+0,4; −0,2) | 59,894 |
| 2980×1020 | 106 | (−0,2; −0,4) | 60,080 |
| 880×1220 | 93 | (−0,4; −0,2) | 60,036 |
| 1600×900 | 88 | No recibido por GTK | 59,728 |

Seis clics confirmados, error máximo 0,4 px lógico por eje (0,5 px físico); el séptimo no produjo evento GTK y se registra como tal. 5295 cuadros decodificados, 5294 presentados, un drop de slot, cero errores decode/drain y cierre limpio sin reconexión. Log 19 ventanas con 5295 cuadros 4:4:4, cero 4:2:0, 10/10 StreamConfig Dual420. El usuario restauró 100 %; la siguiente sesión confirmó DPI 96. Se mantienen las pruebas unitarias de DPI 120/144/168/192/216. La alineación impar/fractional puede dejar pocos píxeles de margen; se preserva muestreo nativo.

### Cursor, organización nativa y recuperación final

Prueba adicional a 1600×900, DPI 96, cap 60, resize real 72 ms, clic descentrado exacto (484,529 en GTK). `GetCursorInfo` con una estructura nueva inicializada en cada llamada confirmó cursor Windows oculto dentro (flags 0, handle 0) y visible al salir a (10,10) (flags 1, handle no nulo, error 0). Antes de corregir el comprobador, la reutilización de la estructura había dado un fallo de API y por ello esos resultados previos no acreditaban la visibilidad exterior. Se conserva la corrección del cursor compuesto T10. Los ensayos de Snap al borde automatizado y mediante selección manual expiraron sin StreamConfig distinto; compatible con movimiento y maximización nativos comprobados, Snap sigue sin evidencia y deberá comprobarse en la validación UI T17/T20. No se modificaron las entradas ni se añadió un atajo local fuera del alcance T11.

Al finalizar, revocación de vínculo y retiro de las tareas temporales Windows comprobados, DPAPI ausente, procesos de prueba cerrados y clon Windows limpio en la base común. Host y temporizador inactivos; eDP-1 único 2880×1800 escala 2 DPMS activo, cuatro workspaces originales y cinco hashes de configuración/estado coincidentes, puertos 48126/48127 libres. Se retiraron los estados cifrados temporales de Linux. Se solicitó retirar la excepción temporal UFW al usuario; estado pendiente de confirmación. T11 completa los criterios de resize, formatos, adaptación, mapeo DPI y modos 30/60 de esta tarea; el objetivo 60 sostenido al máximo y Snap requieren las validaciones indicadas. H3 en progreso, T12 pendiente; sin commit ni push.
