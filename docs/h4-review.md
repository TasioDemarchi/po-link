# REVIEW — H4 · Revisión independiente

Fecha de revisión: 2026-12-21

**Veredicto: CHANGES_REQUIRED**

- Base: `29e5fd668a10cba267b505c29073ba3b25f9efbe`
- Objetivo: working tree de Omarchy, con HEAD `09d03e03edfa247811158ad0f8b8c189c470e9b3`, incluidos archivos nuevos y cambios sin commit.
- Alcance: T13–T16, con foco en continuidad, recuperación, watchdog, orden de restauración, suspensión, permisos e idempotencia.

## Hallazgos

### P1 — Recuperación bloqueada al redistribuir ventanas originales

Archivo: [`apps/linux-host/src/workspaces.py:57`](../apps/linux-host/src/workspaces.py#L57).

`groups()` exige que las ventanas supervivientes de cada workspace original permanezcan juntas y que dos grupos originales no compartan un workspace. Durante una sesión interactiva el usuario puede mover una ventana a otro workspace o agrupar ventanas de distintos workspaces. La recuperación llama a `groups()` después de habilitar el panel y antes de eliminar la salida virtual. Una redistribución legítima puede provocar `Original workspace split` u `Original workspaces merged`.

**Impacto:** quedan pendientes el snapshot y la salida virtual. El watchdog reintenta la misma restauración (`recovery.py:64–72`) y las aperturas posteriores de video devuelven `video_busy` mientras siga activo (`security.rs:400–405`). Esto incumple la recuperación segura exigida por H4 en una situación de uso cotidiano.

**Evidencia:** se ejecutó `groups()` del helper real en un proceso Python aislado, sustituyendo únicamente la consulta de ventanas por datos controlados. Con dos ventanas originales en el workspace 1, la distribución intacta devolvió `{1: 1}`. Al trasladar una de ellas al workspace 3, conservando ambas identidades, se obtuvo `RuntimeError: Original workspace split`. El efecto sobre la restauración y las nuevas aperturas se verificó mediante el flujo de código. No se reprodujo el fallo sobre el escritorio real durante la revisión.

**Corrección requerida:** resolver redistribuciones legítimas de ventanas sin perder aplicaciones y completar la recuperación de forma segura. Mantener la comprobación del panel físico antes de retirar el virtual y el carácter idempotente de la recuperación. Ampliar las pruebas para cubrir separación y agrupación de ventanas, cierre normal y caída abrupta, y confirmar una nueva conexión autenticada tras recuperar.

### P2 — Restauración incompleta de un binding personalizado de tapa

Archivo: [`apps/linux-host/src/lid_policy.py:123`](../apps/linux-host/src/lid_policy.py#L123).

`guard()` comprueba el dispatcher, el estado `locked` y la ausencia de descripción del binding previo, pero no verifica su comando. `release_policy()` restablece siempre `omarchy-system-lid-close` (línea 103). Un binding personalizado que cumpla las comprobaciones puede sustituirse temporalmente y restaurarse con un comando diferente al original.

**Impacto:** se puede alterar el comportamiento de cierre de tapa configurado por el usuario durante la sesión local, aunque los archivos de configuración permanezcan intactos.

**Corrección requerida:** verificar que el binding completo corresponde a la configuración admitida antes de modificarlo o conservar los datos necesarios para restaurarlo exactamente. Comprobar el comportamiento ante configuraciones personalizadas y mantener el bloqueo seguro si termina la sesión con la tapa cerrada. Hallazgo confirmado por inspección del código, sin modificar el binding real.

## Validación

| Comprobación | Resultado |
|---|---|
| `cargo build --offline --locked` | Correcto |
| `cargo fmt --check` | Correcto |
| `cargo clippy --offline --locked --all-targets -- -D warnings` | Correcto |
| `cargo test --offline --locked` | 7/7 aprobadas |
| Reproducción aislada del P1 | Fallo confirmado |
| Registros T16 Linux | PASS de caída de motor y host, reinicio con recuperación pendiente, identidades de aplicaciones, dispositivos de entrada, tapa y bloqueo manual |
| Evidencia Windows y benchmark T15 | Revisada documentalmente en los informes existentes |

Las pruebas del host se repitieron nativamente en Omarchy con Hyprland 0.57.2 y Rust/Cargo 1.100.1. Se consultaron los registros originales `/tmp/po-link-t16-devices-YoBuOM/matrix.log`, `/tmp/po-link-t16-lid-final-q3M4HP/matrix.log`, `/tmp/po-link-t16-lock-xUDpaj/lock.log` y `/tmp/po-link-t16-security-rJV1Jb/security.log`. No se repitieron las pruebas gráficas conjuntas, el benchmark Windows ni los ensayos físicos de tapa o LAN durante la revisión. Se conserva la limitación documentada sobre reinicio completo del sistema operativo.

## Siguiente acción

Corregir ambos hallazgos, validar las regresiones y solicitar una nueva revisión independiente de H4. El P1 bloquea el cierre de H4 y la integración de H5. No se modificó la implementación ni el estado de las tareas durante la revisión. Se añadió este informe por solicitud del usuario.

## Prompt para el agente de implementación

```text
Corregí los hallazgos de la revisión independiente de H4 en docs/h4-review.md.
Base H4: 29e5fd668a10cba267b505c29073ba3b25f9efbe
Objetivo revisado: working tree de Omarchy con HEAD 09d03e03edfa247811158ad0f8b8c189c470e9b3.
Veredicto: CHANGES_REQUIRED.

Leé AGENTS.md, SPEC.md, TASKS.md y el informe. Contrastá los dos hallazgos con el código y corregilos dentro del alcance de H4. Para el P1, cubrí redistribución de ventanas entre workspaces, cierre normal y caída abrupta, con recuperación del panel, conservación de aplicaciones, retirada segura del virtual, limpieza del snapshot y nueva conexión autenticada. Para el P2, verificá la configuración original del binding de tapa, su restauración exacta o rechazo seguro de una configuración no admitida, y el bloqueo al terminar la sesión con la tapa cerrada.

Ejecutá las validaciones del host y las regresiones relevantes de T13–T16. Prepará recuperación independiente antes de pruebas disruptivas y automatizá por SSH las comprobaciones nativas autorizadas cuando corresponda. Registrá los resultados reales y limitaciones en TASKS.md y en un informe de correcciones. Conservá docs/h4-review.md como registro de la revisión. Solicitá una nueva revisión independiente con las referencias exactas y detenete antes de cerrar H4 o integrar H5. Pedí autorización antes de cualquier commit o push.
```
