# REVIEW — H4 · Segunda revisión independiente

Fecha de revisión: 2026-12-21

**Veredicto: APPROVED**

- Base: `29e5fd668a10cba267b505c29073ba3b25f9efbe`
- Objetivo: working tree de Omarchy con HEAD `09d03e03edfa247811158ad0f8b8c189c470e9b3`, incluidos cambios sin commit y archivos nuevos.
- Alcance: T13–T16, con foco en los dos hallazgos de la [primera revisión](h4-review.md) y sus regresiones.

## Hallazgos

Sin hallazgos relevantes pendientes. Ambas correcciones se consideran resueltas.

| Hallazgo anterior | Comprobación |
|---|---|
| P1 · Redistribución de ventanas | `apps/linux-host/src/workspaces.py:72` restaura posiciones originales por identidad de las ventanas supervivientes cuando la correspondencia entre grupos deja de ser inequívoca. Comprueba las posiciones antes de eliminar el monitor virtual y después de recargar la configuración. Los cuatro casos nativos de separación y agrupación con cierre normal y SIGKILL pasaron, con restauración de aplicaciones, panel, archivos y reapertura autenticada. |
| P2 · Binding personalizado de tapa | `apps/linux-host/src/lid_policy.py:78` verifica la versión fijada de Hyprland, el comando efectivo, regla de ejecución y opciones del binding. `apps/linux-host/src/video.rs:26` comprueba la configuración antes de intervenir el escritorio. La restauración verifica la identidad del binding temporal antes de sustituirlo. Los tres casos personalizados (comando, regla y repetición) se rechazaron y conservaron exactamente; el binding estándar se restauró y se verificó nuevamente durante la revisión. |

## Validación

| Comprobación | Resultado |
|---|---|
| Host Linux, `cargo build --offline --locked` | Correcto |
| Host Linux, `cargo fmt --check` | Correcto |
| Host Linux, `cargo clippy --offline --locked --all-targets -- -D warnings` | Correcto |
| Host Linux, `cargo test --offline --locked` | 7/7 aprobadas |
| Binding estándar, `lid_policy.py check` | Correcto, código de salida 0 |
| Matriz nativa final T16 | 7 PASS: `split-close`, `merge-close`, `split-kill`, `merge-kill`, `engine-kill`, `host-kill`, `pending-restart` |
| Regresión P2 | 3 configuraciones personalizadas rechazadas y binding estándar restaurado |
| Regresiones TLS T7/T9/T10 | 21 + 10 + 10 PASS en registros originales |
| T13 y T15 | Registros del host final confirman resize, restauración de aplicaciones, negociación de pausa, cero cuadros durante pausa y reanudación en caps 30/60 |
| Tapa física | Primer ensayo de la ronda con recuperación y nueva apertura autenticada. Ensayo final con cierre ACPI, SIGKILL del motor, restauración del panel y bloqueo seguro con tapa aún cerrada |

Se repitieron nativamente las cuatro validaciones del host y el chequeo del binding estándar en Omarchy, Hyprland 0.57.2. Se constató eDP-1 como único panel, a 2880×1800, escala 2 y DPMS activo, watchdog inactivo y ausencia de snapshots pendientes. El hash del binario del host coincidió con el documentado en las correcciones. Se contrastó la evidencia original de `/tmp/po-link-h4-review-final-5fcnBl/matrix.log`, `/tmp/po-link-h4-review-regression-YF1Pdg/` (P2, TLS, T13 y T15), `/tmp/po-link-h4-review-lid-final-Cz1ni7/matrix.log` y `/tmp/po-link-h4-review-lid-t99HrZ/matrix.log`.

Se validó documentalmente la evidencia previa Windows de T15/T16, conservada porque las correcciones solo afectan al host Linux y los comprobadores. No se repitieron las sesiones gráficas Windows, la matriz disruptiva, el benchmark ni la prueba física de tapa durante la segunda revisión. El intento final de tapa acreditó el bloqueo seguro y restauración del panel, pero agotó la espera de reapertura física antes de comprobar una nueva sesión; el ensayo previo sí completó ese paso. El reinicio físico completo del SO sigue sin probarse. Las validaciones integrales diferidas conservan su destino en TASKS.md.

## Identificación del objetivo revisado

Hashes SHA-256 comprobados para las correcciones y su evidencia:

| Archivo | SHA-256 |
|---|---|
| `docs/h4-review.md` | `77aedd4d5b0c89c6e00e6e567aa379ba5571e5d52c63d049bc53c11768f9ea3c` |
| `docs/h4-review-correcciones.md` | `54865ea0367af4b1c9d214647526568b06b33f8ecb11842e7338526e994fd303` |
| `apps/linux-host/src/workspaces.py` | `49a3328df1e3e62dcbc9dc5864793e55f67a736b0ed5d20d7e04f0ac78b79fbe` |
| `apps/linux-host/src/lid_policy.py` | `bd7fc7f847f9978f7b998934a292077724507a94f8c01b9d12e3e8157eda62b9` |
| `apps/linux-host/src/video.rs` | `932db97754754286dbf452193b0080eeb604fcdc6fafb6e84bf6c5c1e7e574a2` |
| `tests/integration/t16-recovery.py` | `fbaab722b9327bb3198bbf478673d64e345f42956961f92976787698f23294ea` |
| `tests/integration/h4-review-lid.py` | `9267dc867f99423dcd231dcc20692cf09964c46197b8909c0dcd1a9022b4517e` |
| `apps/linux-host/target/debug/po-link-host` | `38fd58ce1e8ea0e5fc3c73a2fe1d445b7c351bdf58996dab81e793f6d0dd4455` |

## Siguiente acción

El agente puede validar este informe contra el objetivo revisado y registrar H4 como Completado en TASKS.md, con T13–T16 completadas. Debe conservar la evidencia y las limitaciones de las pruebas, enlazar la revisión final y gestionar la sincronización entre equipos con las autorizaciones de AGENTS.md. H5 requiere autorización del usuario para continuar su integración. Se añadió únicamente este informe por solicitud del usuario; la implementación y el estado de las tareas permanecen intactos.

## Prompt para el agente de implementación

```text
Validá el informe docs/h4-review-final.md de la segunda revisión independiente de H4.
Base: 29e5fd668a10cba267b505c29073ba3b25f9efbe
Objetivo revisado: working tree de Omarchy con HEAD 09d03e03edfa247811158ad0f8b8c189c470e9b3.
Veredicto: APPROVED.

Contrastá los hallazgos P1 y P2 resueltos con el código, hashes y evidencia nativa. Verificá la aceptación T13–T16 y que el working tree continúe correspondiendo al objetivo aprobado. Si se confirma el informe, registrá H4 como Completado en TASKS.md, enlazá la revisión final y conservá las limitaciones y validaciones diferidas. Informá cualquier bloqueo real. Respetá AGENTS.md, solicitá autorización antes de commit/push y sincronización de equipos, y detenete antes de integrar H5 hasta recibir autorización. Conservá el informe de revisión.
```
