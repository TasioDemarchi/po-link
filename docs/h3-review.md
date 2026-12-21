# REVIEW — H3 · Escritorio remoto interactivo

Fecha de revisión: 2026-12-20

**Veredicto: CHANGES_REQUIRED**

- Base: `1e964e372f05a8c9695fd18bf7d700896c3700d3`
- Objetivo: `3a558d86a7e47ac50d715532afac25ca4e5863c7`
- Alcance: T9–T12, cuatro commits y 35 archivos modificados.

## Hallazgos

### P1 — Desactivación del bloqueo de Windows desde el renderizador

Referencia principal: `apps/windows-client/PoLink.Windows/Network/VideoLauncher.cs:20`.

El cliente inicia Gliff sin fijar `--super-l`. En el upstream Windows fijado por H1 (`46fed40bce8c18294b7330fc767c084b2d0d33cb`), el menú de conexión ofrece *Send Win+L to this machine*. Al habilitarlo, se activa la modificación de la política `DisableLockWorkstation` mientras el renderizador tiene el teclado.

Referencias complementarias en las fuentes upstream parcheadas hasta T12, bajo `crates/gliff-windows/src/`:

- `strip/menu.rs:238` — opción habilitada cuando no existe un bloqueo de configuración.
- `machine_choices.rs:417` — `--super-l` fija el valor e impide cambiarlo desde el menú.
- `window.rs:1469` — persistencia de la elección y aplicación en la sesión activa.
- `grab.rs:656` — aplicación de la política durante el agarre.
- `lockreg.rs:329` — escritura de valor 1 en la política de bloqueo.

**Impacto:** el usuario puede desactivar temporalmente el bloqueo de Windows desde po-link, incumpliendo el requisito de SPEC.md de conservar las protecciones del sistema.

**Corrección recomendada:** iniciar el motor con `--super-l chord` y verificar que el menú impida activar la modificación del registro. Comprobar en Windows que la política original se conserva durante el foco, después de perderlo y al cerrar la sesión.

Evidencia: hallazgo por inspección del código, pendiente de reproducción nativa.

### P2 — Configuración de color incompatible con el servidor

Referencia principal: `apps/windows-client/PoLink.Windows/Network/VideoLauncher.cs:17`.

La configuración inicial habilita `sharp_colour`, pero el menú de Gliff permite desactivarla. La elección se aplica en la siguiente conexión y el cliente en modo estándar anuncia únicamente Single420. El servidor en modo interactivo estricto exige Dual420.

Referencias complementarias:

- Upstream Windows, `crates/gliff-windows/src/strip/menu.rs:223` — opción Sharp colour habilitada.
- Upstream Windows, `crates/gliff-windows/src/session.rs:68` — modalidades de color anunciadas.
- `apps/video-engine/patches/gliff-v0.5.1-interactive.patch:39` — exigencia de Dual420.

**Impacto:** la siguiente conexión desde el renderizador puede fallar por incompatibilidad de color.

**Corrección recomendada:** mantener obligatoria la configuración 4:4:4 de po-link durante toda la sesión, incluidas las reconexiones desde el renderizador.

Evidencia: hallazgo por inspección del código, pendiente de reproducción nativa.

### P3 — Acumulación de carpetas temporales por sesión

Referencia principal: `apps/windows-client/PoLink.Windows/Network/VideoLauncher.cs:14`.

Cada apertura crea una carpeta temporal con un identificador nuevo, configuración y estadísticas. El cierre del proceso en `PreviewViewModel.cs` no elimina la carpeta.

**Impacto:** los archivos se acumulan durante el uso cotidiano.

**Corrección recomendada:** gestionar la eliminación de los directorios creados por la aplicación al terminar el proceso, incluyendo los fallos de inicio.

Evidencia: hallazgo por inspección del código. Severidad baja, no bloqueante.

## Validación

| Comprobación | Resultado |
|---|---|
| Cargo build offline con lockfile | Correcto |
| Cargo fmt --check | Correcto |
| Cargo Clippy con todas las advertencias como errores | Correcto |
| Cargo test offline con lockfile | 6/6 aprobadas |
| Logs nativos existentes de Windows T12 | 1339 pruebas unitarias y 35 de integración aprobadas |
| Evidencia conjunta T9–T12 | Revisada documentalmente |

Las pruebas del host se ejecutaron durante la revisión. La primera ejecución aislada falló por restricciones de creación de sockets Unix y la repetición fuera del sandbox aprobó las seis pruebas. Se consultaron los logs de compilación y pruebas nativas de Windows disponibles localmente, así como la evidencia registrada de resolución dinámica, DPI, teclado, mouse, foco, Alt+Tab, overlay y color 4:4:4. Las pruebas gráficas y conjuntas no se repitieron durante esta revisión.

Las pruebas diferidas a T20 mantienen el estado documentado en TASKS.md. Sigue pendiente la confirmación del retiro de la regla UFW temporal registrada en H3.

## Siguiente acción

Verificar los hallazgos contra el código y reproducirlos cuando sea posible. Corregir P1 con autorización del usuario, resolver P2 y evaluar P3. Ejecutar las validaciones pertinentes y solicitar una nueva revisión independiente enfocada en los hallazgos y posibles regresiones antes de iniciar H4.

Durante la revisión no se modificaron archivos de implementación. Este informe se incorporó posteriormente por solicitud del usuario.
