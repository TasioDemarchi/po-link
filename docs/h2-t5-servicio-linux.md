# H2 · T5 — Servicio Linux

Fecha: 2026-12-20. Base Git: `273b56f1afefb66f417874359b6724fea6d3e45b`. H1 aprobado por revisión independiente ([dictamen](h1-review.md)).

## Implementación

Cargo/Rust 1.100.1, edición 2021 compatible con la base de Gliff. Servicio `po-link-host` 0.1.0, dependencias fijadas en Cargo.lock (libc, serde y serde_json; tempfile para pruebas). El proceso se ejecuta como el usuario de la sesión. La unidad systemd de usuario define permisos de ejecución privados y parada acotada. En ejecución directa se exige una ruta absoluta de socket dentro de un directorio privado propiedad del usuario actual. Un fallo de bind conserva el socket de la instancia existente.

El [contrato de conexión V1](../protocol/v1/connection.md) define framing JSON, negociación de versión, disponibilidad y errores. Se limita a IPC local sin acciones sobre el escritorio. La implementación, comandos de ejecución y unidad se encuentran en [apps/linux-host](../apps/linux-host/README.md).

## Seguimiento de H1

La variante Linux seleccionada permanece fijada a Gliff v0.5.1 (upstream `fc8cb3bf7e940ac8820ca16efb3735c150283061`). T5 establece el proceso de control local; el motor de video se integra en T9, tras completar la conexión segura de H2.

- **P2-4:** para integrar Gliff se extraerán solamente los cambios funcionales seleccionados en H1: piso de cuatro cuadros en vuelo en el controlador de tasa, pacing por fase (conservar fase si el retraso es inferior a medio intervalo y reiniciar tras una demora mayor o igual), y techo de FPS configurable de 30/60 con salida virtual a 60 Hz. Se conservarán VA-API, Dual420 con reconstrucción 4:4:4, resolución nativa y captura sin solapamiento. Los parches históricos no se incorporan como dependencias ni se habilitan rutas diagnósticas/Vulkan Video experimentales. La instrucción histórica de reproducción se corrigió para indicar `git apply --unidiff-zero` en el parche de diagnóstico; los parches y sus hashes permanecen válidos.
- **P3-5:** la futura configuración de sesión validará el techo de FPS como 30 o 60 y resolverá una vez sus opciones al comenzar la sesión, pasándolas como valores a las rutas de pacing y adaptación. El proceso T5 no consulta las variables experimentales `POLINK_T4_*`. El cierre de ambos hallazgos en el motor requiere verificar esta implementación en T9.

La configuración persistente de preferencias corresponde a T18. El inventario de dependencias/licencias de Gliff y la distribución de códecs continúan sujetos a las tareas señaladas en el informe H1.

## Validación nativa

Omarchy, kernel 7.3.6-17-omarchy x86_64, Hyprland 0.57.2, Rust y Cargo 1.100.1. El panel físico eDP-1 estaba activo a 2880×1800 a 60 Hz, escala 2 y DPMS activo al consultar `hyprctl monitors all`. No se ejecutaron cambios en monitores, workspaces ni política energética.

Desde `apps/linux-host`:

- `cargo build --offline --locked`, `cargo fmt --check` y `cargo clippy --offline --locked --all-targets -- -D warnings`: exitosos.
- `cargo test --offline --locked`: 4 pruebas exitosas (2 unitarias y 2 de proceso). El primer intento aislado devolvió EPERM al crear un socket; la ejecución nativa autorizada pasó. Se comprobaron respuesta V1, errores de versión, tipo y formato, límite de tamaño y plazo de recepción, permisos 0600, rechazo de directorio público y segunda instancia, parada SIGTERM/SIGINT con código 0, retiro del socket y reinicio.
- `cargo run --offline --locked -- --socket <directorio privado>/control.sock`: respuesta hello V1, estado idle y streaming indisponible; SIGTERM con código 0 y socket retirado.
- Unidad transitoria de usuario `po-link-t5-validation-253337` mediante `systemd-run --user` con los atributos de servicio documentados: activa/running, `NoNewPrivileges=yes`, respuesta hello, reinicio con nueva respuesta, dos mensajes de parada y retiro del directorio de ejecución. Se verificó estado inactivo después de detener la unidad. La unidad transitoria utiliza el binario de desarrollo; la instalación de la unidad persistente pertenece a T19.

H2 conserva las tareas T6–T8 pendientes y su revisión independiente obligatoria al cierre del hito. No se requieren pruebas Windows para T5.
