# REVIEW — H2 · Conexión y vinculación segura

Fecha de revisión: 2026-12-20

**Veredicto: CHANGES_REQUIRED**

- Base: `273b56f1afefb66f417874359b6724fea6d3e45b`
- Objetivo: `b3ecd31955a257fdfdad04cfd981d2625b33aca1`
- Alcance: T5–T8, incluyendo la excepción autorizada de la prueba física sin WAN.

## Hallazgos

### P1 — Pérdida del vínculo con dos instancias simultáneas de Windows

Referencia principal: `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:344`.

El cliente persiste el token candidato antes de solicitar la vinculación. Dos instancias abiertas antes de crear un vínculo pueden operar con estados en memoria independientes y sobre el mismo archivo DPAPI. Si la primera instancia se vincula correctamente, la segunda puede sobrescribir su token, recibir `already_linked` y eliminar el archivo compartido durante el manejo del rechazo.

Referencias complementarias para verificar el escenario:

- `apps/windows-client/PoLink.Windows/App.xaml.cs:7` — inicio de la aplicación.
- `apps/windows-client/PoLink.Windows/Preview/PreviewViewModel.cs:354` — eliminación de la credencial ante rechazo.
- `apps/windows-client/PoLink.Windows/Network/LinkCredentialStore.cs:37` — persistencia con reemplazo del archivo.
- `apps/linux-host/src/security.rs:311` — rechazo de una nueva vinculación cuando ya existe una activa.

**Impacto:** Windows puede perder el token válido mientras Linux conserva el vínculo, impidiendo la reconexión tras reiniciar el cliente.

**Corrección recomendada:** garantizar exclusión entre instancias y validar el escenario con dos clientes abiertos. Preservar el mecanismo de recuperación ante pérdida de la respuesta de vinculación.

Evidencia: hallazgo por inspección del código, pendiente de reproducción nativa en Windows.

### P2 — Reconexión sin alternativa de IP manual tras cambio de dirección

Referencia principal: `apps/windows-client/PoLink.Windows/Network/SecureControl.cs:48`.

Si falla el acceso a la dirección guardada, el cliente busca el host mediante descubrimiento LAN. La entrada manual de IP está disponible en el flujo de vinculación, que se deshabilita cuando existe una credencial.

**Impacto:** si cambia la IP del host y falla el descubrimiento UDP, el usuario no puede recuperar el vínculo por IP manual desde la interfaz actual.

**Corrección recomendada:** permitir introducir la IP durante la reconexión, conservar la huella y el token, y persistir la dirección únicamente después de autenticación TLS exitosa.

Evidencia: hallazgo por inspección del código, pendiente de reproducción nativa en la condición descrita.

## Validación

| Comprobación | Resultado |
|---|---|
| Cargo build offline con lockfile | Correcto |
| Cargo fmt --check | Correcto |
| Cargo Clippy con todas las advertencias como errores | Correcto |
| Cargo test offline con lockfile | 6/6 aprobadas |
| Evidencia conjunta Windows–Omarchy | Revisada documentalmente |
| Excepción física sin WAN | Conforme |

La evidencia conjunta corresponde al commit técnico `c2a79a6a1fb9245d88467d7b2a5e9bb043973629`. Los cambios posteriores hasta el objetivo revisado son documentales. Las pruebas gráficas Windows y los ensayos de seguridad conjuntos se evaluaron mediante la evidencia registrada, sin repetirlos durante esta revisión.

### Excepción sin WAN

El usuario autorizó explícitamente diferir la prueba física sin WAN de T8 a T20. La excepción se registra en TASKS.md y en docs/h2-t8-reconexion.md. SPEC.md conserva el criterio de funcionamiento con WAN desconectada y LAN operativa. El corte Wi-Fi anterior acredita recuperación del enlace, sin acreditar el escenario físico sin WAN.

La excepción no constituye un bloqueo para H2 y la prueba sigue pendiente para T20.

## Siguiente acción

Validar los hallazgos contra el código y reproducirlos cuando sea posible. Si se confirma el P1, corregirlo con autorización del usuario y cubrir la regresión. Evaluar si corresponde corregir el P2 dentro de H2. Solicitar una nueva revisión independiente enfocada en los hallazgos y posibles regresiones antes de continuar H3.

El repositorio quedó sin modificaciones durante la revisión.
