# REVIEW — H2 · Conexión y vinculación segura (segunda revisión)

Fecha de revisión: 2026-12-20.

**Veredicto: APPROVED**

- Base del hito: `273b56f1afefb66f417874359b6724fea6d3e45b`.
- Objetivo revisado: `d693793ed08cad04bca473453c7900e37b373e5d`.
- Objetivo de la primera revisión: `b3ecd31955a257fdfdad04cfd981d2625b33aca1`.
- Alcance: T5–T8, con foco en las correcciones P1 y P2 del [primer informe](h2-review.md), sus pruebas de regresión y la excepción autorizada sin WAN.

## Hallazgos

| Hallazgo anterior | Resultado |
|---|---|
| P1 — Pérdida de credenciales por instancias simultáneas | Resuelto |
| P2 — Reconexión sin alternativa de IP manual | Resuelto |

**Sin nuevos hallazgos relevantes.**

### P1 — Exclusión entre instancias Windows

- `apps/windows-client/PoLink.Windows/App.xaml.cs:17`: adquisición del bloqueo exclusivo antes de crear el modelo de vista y cargar la credencial DPAPI.
- `apps/windows-client/PoLink.Windows/Network/LinkCredentialStore.cs:18`: archivo de sincronización por usuario abierto con `FileShare.None`.
- El bloqueo se conserva durante la vida de la instancia operativa. Una segunda instancia se rechaza antes de acceder a la credencial y termina con código 3.
- Se preserva el guardado del token candidato antes de enviar la solicitud de vinculación, necesario para recuperar el vínculo si se pierde la respuesta.

La evidencia nativa documenta exclusión con dos procesos, liberación del bloqueo tras cierre normal y terminación forzada, recuperación de una respuesta de vinculación descartada y funcionamiento independiente de la previsualización.

### P2 — Reconexión manual con el vínculo existente

- `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:117`: comando de conexión manual.
- `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:403`: validación de la dirección IPv4 privada en LAN, conservación de huella y token y autenticación TLS directa.
- `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:409`: persistencia de la dirección tras autenticación exitosa.
- `apps/windows-client/PoLink.Windows/Views/HomeView.xaml`: entrada manual de IP desde los estados No disponible y Error de enlace.

La evidencia nativa documenta reconexión con UDP bloqueado, rechazo de IP pública, preservación del vínculo al cancelar o detectar una identidad incompatible, eliminación de credencial rechazada por el host auténtico y persistencia de la nueva dirección tras reiniciar.

Ambas correcciones preservan la autenticación TLS, la persistencia segura de credenciales y la recuperación del vínculo.

## Validación

### Pruebas ejecutadas durante la segunda revisión

| Comprobación | Resultado |
|---|---|
| `cargo build --offline --locked` | Correcto |
| `cargo fmt --check` | Correcto |
| `cargo clippy --offline --locked --all-targets -- -D warnings` | Sin advertencias |
| `cargo test --offline --locked` | 6/6 aprobadas |
| `git diff --check` sobre el rango de correcciones | Correcto |

El código Rust y el protocolo permanecen idénticos al objetivo de la primera revisión. El SHA-256 del binario Linux coincide con el registrado durante la validación conjunta: `a668a81727805ae38f091ed928fd2f2751a05e72ba6d95ad94dddb8a5d287ab0`.

### Evidencia Windows revisada

Se inspeccionaron los cambios de implementación y el comprobador de regresión `tests/integration/t7-windows/ReviewRegression.cs`, junto con los resultados de las pruebas nativas y de UI Automation registrados en [T8](h2-t8-reconexion.md#correcciones-tras-revisión-independiente-de-h2).

La evidencia incluye compilación WPF y del comprobador sin errores ni advertencias, exclusión de procesos, recuperación de respuesta perdida, reconexión manual en 488 ms, apertura automática posterior en 1.312 ms y revocación efectiva.

Las pruebas nativas Windows se verificaron documentalmente y mediante inspección de su código. No se volvieron a ejecutar en esta segunda revisión. El comando `dotnet test` consignado en la evidencia no dispone de un proyecto unitario WPF.

### Excepción sin WAN

La excepción autorizada por el usuario permanece registrada en TASKS.md y se conserva la prueba física con la WAN del Deco desconectada y la LAN operativa como obligación de T20. El escenario continúa pendiente y no bloquea la aprobación de H2.

## Siguiente acción

Codex puede cerrar H2 como completado y continuar con H3 previa autorización del usuario. El repositorio quedó sin modificaciones durante la segunda revisión técnica.
