# REVIEW — H5 · Segunda revisión de vinculación por aprobación local

Fecha de revisión: 2026-12-21

**Veredicto: APPROVED**

- Base: `8b0570315a68b5edd47c17b2745d21add4f50b7e`
- Objetivo: working tree de `/home/tachi/dev/po-link`, con HEAD en la base indicada, incluidos archivos modificados y nuevos.
- Alcance: correcciones P1 y P2 de la [primera revisión independiente](h5-review.md) y sus regresiones.
- Evidencia: [h5-review-fixes.md](h5-review-fixes.md).

## Hallazgos

Sin hallazgos relevantes pendientes. Ambas correcciones se consideran resueltas.

### P1 — Cancelación con pérdida de red (resuelto)

`PreviewViewModel.cs` persiste `CancellationPending` dentro de la credencial DPAPI antes de señalar la cancelación al poll en curso. También contempla el cierre de ventana durante la espera y la cancelación explícita después de un resultado incierto. El estado se conserva durante los reinicios si la reconciliación falla.

`SecureControl.cs` impide autenticar, reconectar, solicitar aprobación o abrir canales de video y entradas con una credencial marcada. La reconciliación usa la huella TLS fijada y el token exacto: solicita `pair_cancel` y, ante `already_linked`, `revoke`. Se elimina la credencial local al confirmar cancelación, revocación o rechazo autenticado del token durante la revocación. La interfaz permite reintentar, incluso tras un cambio de IP, y la conexión automática queda inhibida mientras persiste la cancelación.

Se contrastaron los registros originales del host y del cliente Windows. La versión base reprodujo la autenticación posterior a la cancelación. Los casos corregidos DropCancel, DropRevoke y cancelación explícita posterior a una respuesta incierta conservaron la intención entre ejecuciones, bloquearon el acceso ordinario y terminaron con el token revocado y rechazado por Linux. LostReply acreditó que una respuesta exitosa perdida, sin cancelación explícita, sigue siendo recuperable mediante autenticación normal. La prueba nativa de cierre de ventana durante la espera y reinicio también pasó.

La representación DPAPI conserva la compatibilidad con los registros H2 anteriores de tres campos. La protección de canales alcanza al puente de video, que reutiliza `SecureControl`.

### P2 — Caducidad durante consulta de bloqueo (resuelto)

`apps/linux-host/src/security.rs` comprueba nuevamente `approval.expires` después de consultar el estado de bloqueo del escritorio y justo antes de persistir el vínculo. La prueba `approval_expiring_during_lock_check_cannot_commit` fuerza que esa consulta termine fuera de plazo y verifica el rechazo, la inexistencia de un vínculo persistido y la autenticación posterior denegada. Incluye el rechazo de escritorio bloqueado y el caso positivo con aprobación vigente. La prueba se ejecutó nuevamente durante esta revisión y pasó.

## Validación

| Comprobación | Resultado |
|---|---|
| `cargo fmt --check` | PASS |
| `cargo build --offline --locked` | PASS |
| `cargo clippy --offline --locked --all-targets -- -D warnings` | PASS |
| `cargo test --offline --locked` | 9/9 PASS (6 unitarias y 3 de proceso) |
| Regresión P1 en versión base | Fallo original corroborado en registros Linux y Windows |
| Matriz DropCancel, DropRevoke, LostReply y cancelación explícita tardía | Registros originales Linux y Windows corroborados |
| Cancelación y cierre de ventana WPF durante solicitud | Registros originales Windows corroborados |
| Compatibilidad DPAPI H2, TLS e inscripción H5 | Evidencia nativa documentada revisada |
| Identidad de los archivos Windows del objetivo de prueba | 8/8 SHA-256 coincidentes con Omarchy, comprobados por SSH estricto |
| Binario host | SHA-256 coincidente con el informe de correcciones |
| `git diff --check` | PASS |

Durante la segunda revisión se repitieron las validaciones Rust en Omarchy. El fixture de red está ignorado por defecto y sus ejecuciones originales se verificaron mediante registros. Se accedió por SSH de identidad estricta al checkout Windows `D:\dev\po-link-h5-review-test` y a los registros `D:\dev\po-link-h5-review-evidence`, verificando la referencia Git base y los ocho hashes de archivos. Las pruebas gráficas Windows, el fixture de red y la matriz completa H3–H4 se evaluaron a partir de la evidencia registrada, sin repetirlas. Las validaciones integrales de T20 siguen pendientes.

## Identificación del objetivo revisado

| Archivo | SHA-256 |
|---|---|
| `docs/h5-review.md` | `964e1f1caaa8988017c29d49d28aad1a234e49f30bde4542b0b1da7c69ea9442` |
| `docs/h5-review-fixes.md` | `348fa9eccf5a8bfd79afda4c93029d879b9ce7f1fdf0f42c5e542c7cf7490de2` |
| `apps/linux-host/src/security.rs` | `694e6f5898f39ab5c57cdb26b4f1ba3303e89b7f02214b6c82067b6703230bb6` |
| `apps/linux-host/src/security/windows_race_fixture.rs` | `4784581de6b1c954f7ba4d8f3a26b632d72cc7f9f55ac83c43a339804ace3747` |
| `apps/linux-host/target/debug/po-link-host` | `b9d5a01dcfb9e4454ecd84c7cca2e2ac5693dc03429d55cb69520223bc879aa0` |
| `apps/windows-client/PoLink.Windows/MainWindow.xaml.cs` | `709809d8c9aebeeb82d552092372bc5edb3635200b8649f6897264686e19782d` |
| `apps/windows-client/PoLink.Windows/Network/LinkCredentialStore.cs` | `e0fdccf50d666f9f3bdfa5c5cac0679138e5503a2657e33d5b373004b11a258c` |
| `apps/windows-client/PoLink.Windows/Network/SecureControl.cs` | `4a44746ae9246e027c0f961cf4da917a5d670e3e245b56017668054e8dca1a27` |
| `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs` | `7e224c8dbc3b89abae07fd62d9fe796f1fc4b38d5a517f2811ec8a0a51f6be94` |
| `apps/windows-client/PoLink.Windows/Views/HomeView.xaml` | `75caec991aa085f718483174828c01b6c617d74e3d15a80af9c64385f9bd6178` |
| `tests/integration/t7-windows/CancellationRegression.cs` | `8fb694bc3f95acff5c969c86e86bc661b1035562e8c73fbcaa64bf5ab7a4ede9` |
| `tests/integration/t7-windows/Program.cs` | `f270b19d95e1e3de2f5fa973342da3c7e33c17c55e34285b350ae9e7d04c6e90` |
| `tests/integration/approval-windows.ps1` | `e8314e26a834ae1b332a688bcc2774266f9e3ccb4b04baa9a79f4cc5de54255a` |

## Siguiente acción

Registrar en TASKS.md la aprobación independiente de la ampliación de vinculación y sus correcciones, comprobando la identidad del objetivo y conservando las limitaciones documentadas. H5 continúa en progreso hasta satisfacer la aceptación de T20. Solicitar autorización para commit/push, sincronización y avance a T20 según AGENTS.md.

La revisión independiente concluyó sin modificar los archivos del proyecto. Este informe se añadió posteriormente por solicitud del usuario.
