# REVIEW — H5 · Vinculación por aprobación local

Fecha de revisión: 2026-12-21

**Veredicto: CHANGES_REQUIRED**

- Base: `3a48f73b806c5ae78dde18b319ce60eb1d7a052c`
- Objetivo: `8b0570315a68b5edd47c17b2745d21add4f50b7e`
- Alcance: ampliación de autenticación posterior a T19, incluyendo inscripción, aprobación local, cancelación, caducidad, revocación, almacenamiento de secretos y compatibilidad con H2–H4.
- Evidencia de implementación: [h5-vinculacion-aprobacion-local.md](h5-vinculacion-aprobacion-local.md).

## Hallazgos

### P1 — Un vínculo cancelado puede quedar activo y reconectarse

Referencia principal: `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:578`.

El cliente protege y persiste la credencial candidata antes de enviar la solicitud. Esto permite recuperar un vínculo si Linux confirma la operación pero Windows pierde la respuesta. La aplicación también utiliza esa misma credencial al cancelar, para solicitar `pair_cancel` y, si Linux responde `already_linked`, intentar una revocación explícita. Si esa comunicación falla, puede quedar guardada una credencial válida sin que se persista la intención de cancelar.

Escenario identificado:

1. Windows solicita el vínculo y guarda el token candidato mediante DPAPI.
2. El usuario autoriza en Omarchy. El último `pair_poll` confirma el vínculo y persiste su hash en Linux.
3. El usuario pulsa Cancelar mientras ese último poll está en curso.
4. Se pierde la respuesta o la red falla durante `pair_cancel` o `revoke`. La limpieza conserva la credencial candidata ante la incertidumbre.
5. Al restablecerse la red y reiniciarse Windows, la aplicación carga el token guardado y puede autenticarse. Si la conexión automática está habilitada, también puede iniciar una sesión de video.

Referencias complementarias:

- `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:387` — cancelación de la operación en espera.
- `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:550` — escritura anticipada de la credencial DPAPI.
- `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:565` — espera de la autorización y comprobación de cancelación.
- `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:581` — reconciliación y revocación al cancelar; el fallo de revocación puede conservar el vínculo candidato.
- `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:308` y `:326` — carga de la credencial al iniciar y autenticación automática.
- `apps/linux-host/src/security.rs:472` y `:478` — persistencia del vínculo y respuesta `already_linked` cuando la cancelación llega después de la confirmación.

**Impacto:** una cancelación explícita en Windows puede terminar en un vínculo persistente y permitir acceso posterior sin completar una nueva vinculación. La aplicación pierde la intención del usuario al reiniciarse. El caso exige una confirmación local previa de Omarchy y una carrera durante la cancelación; no constituye un acceso inicial sin consentimiento del host.

**Corrección recomendada:** conservar de forma persistente y protegida la intención de cancelar cuando el resultado remoto es incierto. Mientras esa cancelación siga pendiente, impedir el uso de la credencial para conexiones ordinarias, incluidas las automáticas. Reintentar la cancelación o revocación del token exacto cuando se pueda autenticar al host. Retirar los datos locales al confirmar la cancelación, revocación o ausencia definitiva del vínculo. Preservar la recuperación de respuestas perdidas de una vinculación que el usuario no canceló y el flujo manual H2.

**Regresión a cubrir:** confirmar el vínculo en Linux, perder la respuesta final, pulsar Cancelar y provocar un fallo de red durante la limpieza. Reiniciar Windows y recuperar la red. Verificar que el cliente no abre una sesión, que reconcilia la cancelación y que el token termina rechazado por Linux. Cubrir también el fallo de `revoke` tras recibir `already_linked`, el funcionamiento con conexión automática habilitada y el caso de respuesta perdida sin cancelación explícita.

Evidencia: hallazgo por inspección del flujo de control en el objetivo Git. La reproducción nativa de esta carrera específica queda pendiente. La evidencia original acredita una cancelación ordinaria exitosa.

### P2 — La comprobación de caducidad precede a una operación bloqueante

Referencia principal: `apps/linux-host/src/security.rs:465`.

`poll_approval` comprueba si la aprobación está vigente mediante `Instant::now() >= approval.expires`. A continuación llama a `desktop_unlocked()` y, si la consulta resulta favorable, persiste el vínculo con `change_digest(Some(digest))`. La consulta ejecuta un comando de Omarchy con un timeout de dos segundos (`apps/linux-host/src/power.rs:84`). Si el poll llega cerca del fin del plazo, la consulta puede terminar después del vencimiento y la escritura del vínculo procede sin volver a comprobarlo.

**Impacto:** el host puede aceptar un vínculo fuera del plazo de 120 segundos definido en el contrato. El defecto requiere una aprobación válida anterior y una consulta de bloqueo que atraviese el límite temporal.

**Corrección recomendada:** volver a comprobar la caducidad inmediatamente antes de iniciar la persistencia del vínculo, después de la consulta de bloqueo. Si venció, retirar la solicitud y responder `pairing_denied` sin crear el vínculo.

**Regresión a cubrir:** simular o controlar una consulta de bloqueo que comienza antes de la caducidad y termina después de ella. El poll debe ser rechazado y una autenticación posterior con ese token también debe fallar. Conservar el caso positivo de aprobación vigente y la comprobación de escritorio desbloqueado.

Evidencia: hallazgo por inspección del orden de operaciones. La prueba Rust `expired_approval_cannot_remain_authorized` pasó, pero cubre una aprobación que ya estaba vencida al comenzar la comprobación. La carrera descrita queda pendiente de reproducción.

## Validación de la revisión

| Comprobación | Resultado |
|---|---|
| `cargo fmt --check` | PASS |
| `cargo build --locked --offline` | PASS |
| `cargo clippy --locked --offline --all-targets -- -D warnings` | PASS |
| `cargo test --locked --offline` | 8/8 PASS |
| TLS fijado, DPAPI, systemd-creds y controles de inscripción | Revisados por inspección |
| Compatibilidad del contrato de vinculación manual H2 | Revisada por inspección y evidencia registrada |
| Aprobación, rechazo, cancelación y revocación ordinarias en ambos equipos | Evidencia documental favorable |
| `git diff --check` | PASS |

Las validaciones Rust se ejecutaron en Omarchy con Rust y Cargo 1.100.1. Durante esta revisión no se repitieron las pruebas gráficas y de integración nativas Windows, ni los ensayos de streaming H3/H4. Se consultó la evidencia registrada por la implementación. El árbol Git estaba limpio y coincidía con el objetivo revisado antes de generar este informe por solicitud del usuario.

## Siguiente acción

Verificar ambos hallazgos contra el código y reproducirlos cuando sea técnicamente posible. El P1 es bloqueante para la aprobación de la ampliación. Corregir los hallazgos confirmados con autorización del usuario, añadir las regresiones específicas y validar la compatibilidad con H2–H4. Registrar resultados y limitaciones en TASKS.md y en la documentación de correcciones. Solicitar nueva revisión independiente antes de T20.
