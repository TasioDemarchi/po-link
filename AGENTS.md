# po-link — Instrucciones operativas

Leer SPEC.md, AGENTS.md y TASKS.md antes de implementar. SPEC define alcance; TASKS define orden, entorno y aceptación. No ampliar alcance sin autorización.

## Arquitectura y herramientas
Monorepo Git privado, clonado nativamente en Windows y Omarchy. Propuesta provisional: C#/.NET WPF cliente, Rust servicio Linux, Hyprland IPC, aceleración gráfica por hardware, JSON para configuración no secreta. Evaluar Sunshine/Moonlight y Omarchy-Stream como candidatos, no asumir resize en vivo ni integración viable; revisar licencias y compatibilidad antes de adoptar. Control autenticado/cifrado (TCP/TLS candidato); no inventar protocolo de video. H1 decide motor, dependencias y versiones. Mantener interfaces claras sin implementar roles futuros.

Estructura propuesta: apps/windows-client, apps/linux-host, protocol (contratos versionados, no secretos), tests/integration, scripts, docs. Registrar decisiones y evidencia en docs. Convenciones nativas de cada lenguaje, cambios pequeños, errores explícitos y logs sin secretos.

## Comandos y entorno
Antes de modificar, comprobar SO, git status --short, git rev-parse HEAD y versión de herramientas. Linux: hyprctl version; hyprctl monitors all; rustc --version; cargo --version. Windows PowerShell: dotnet --info. Instalar dependencias solo con autorización y según versiones aprobadas H1. Tras crear proyectos, desde apps/linux-host: cargo build, cargo run, cargo fmt --check, cargo clippy --all-targets -- -D warnings, cargo test. Desde apps/windows-client: dotnet restore, dotnet build, dotnet run --project <ruta-del-proyecto-WPF>, dotnet test. Son comandos previstos, no comprobados; reemplazar marcador y documentar comandos exactos, instalación, ejecución y pruebas de integración cuando existan. No afirmar que se ejecutaron si no fue así. No usar WSL/VM como sustituto de validación gráfica nativa.

## Trabajo entre equipos
Una sesión activa de implementación por vez; tareas Linux en Omarchy, Windows en PC gamer, Ambos requieren evidencia de los dos. Antes de cambiar equipo, validar cambios, actualizar TASKS con evidencia y estado, pedir autorización para commit/push. En el otro equipo comprobar árbol limpio y sincronizar (git pull --ff-only) tras autorización; no sobrescribir cambios ni hacer force push. Si hay cambios sin sincronizar, detener y resolver con usuario. Registrar commit/versión de ambos binarios en pruebas conjuntas; no marcar completada una prueba de otro SO sin evidencia. Mantener documentos y contratos sincronizados. No almacenar secretos ni capturas sensibles en Git.

Automatizar por SSH todas las operaciones autorizadas que sea posible ejecutar en la otra PC o notebook, incluidas las verificaciones, compilaciones y pruebas nativas. Pedir intervención manual solo cuando sea técnicamente necesaria, por ejemplo por acceso físico o privilegios interactivos. Mantener las comprobaciones de identidad SSH y las autorizaciones de sincronización y cambios requeridas por estas instrucciones.

## Ejecución de Codex
- Ejecutar una tarea por defecto; varias solo si usuario autoriza rango o hito completo.
- Respetar alcance y aceptación; validar antes de marcar completada; actualizar TASKS con progreso real, evidencia, bloqueos y referencia Git inicial de cada hito si disponible.
- No realizar commits automáticamente sin autorización. No instalar servicios privilegiados ni alterar energía/monitores permanentemente sin autorización. Preparar recuperación local antes de pruebas disruptivas.

## Cierre de hitos
Verificar criterios y ejecutar validaciones; informar avance, cómo probarlo y si requiere revisión. Si no requiere, continuar solo dentro de ejecución autorizada. Si requiere, marcar pendiente de revisión y detenerse antes del siguiente hito incluso con rango mayor autorizado.

## Solicitud de revisión
Notificar al usuario y generar pedido copiable, sin iniciar Antigravity automáticamente:

```
Usá la skill reviewer.
Hito: [identificador]
Base: [referencia Git inicial]
Objetivo: [referencia Git final o working tree]
Foco adicional: [opcional, solo si no está documentado]
```

Omitir opcionales innecesarios. Si faltan referencias Git, indicar archivos modificados y limitación. Asegurar que el reviewer tenga acceso al objetivo exacto y evidencia de ambos equipos; no repetir documentos ni diffs completos.

## Recepción de revisión
APPROVED, CHANGES_REQUIRED o INCONCLUSIVE. Verificar hallazgos contra código real; distinguir válidos e inválidos; proponer correcciones e implementarlas solo con autorización. Validar y solicitar nueva revisión cuando corresponda; actualizar TASKS. P0/P1 y aceptación obligatoria incumplida bloquean; P2/P3 no necesariamente. No cerrar hito con revisión obligatoria sin aprobación independiente o autorización explícita para omitirla; INCONCLUSIVE no equivale a aprobación.
