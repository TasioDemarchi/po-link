# po-link — Instrucciones del proyecto

## Contexto y arquitectura

- Monorepo Git privado para acceder desde una PC gamer Windows a la sesión existente de una notebook Omarchy (Arch Linux, Hyprland/Wayland) por LAN. [SPEC.md](SPEC.md) define el alcance, [DESIGN.md](DESIGN.md) el diseño aprobado y [TASKS.md](TASKS.md) el plan y su evidencia.
- Cliente nativo C#/.NET 10 WPF (`PoLink.Windows`) y puente `PoLink.VideoBridge`; SDK 10.0.405 x64. Servicio Linux `po-link-host` en Rust/Cargo 1.100.1, systemd de usuario, IPC Hyprland 0.57.2 y helpers Python 3.
- Motor elegido en H1: Gliff Linux v0.5.1 + Gliff Windows zero-copy D3D11 basado en v0.6.0, con parches locales, aceleración por hardware y Dual420 (reconstrucción 4:4:4). Respetar los commits, dependencias, versiones, licencias y orden de aplicación fijados en [apps/video-engine/README.md](apps/video-engine/README.md). Usar Rust 1.99.1, MSVC/Windows SDK y NASM 3.02 para el motor Windows. Sunshine/Moonlight y Omarchy-Stream se evaluaron durante H1 (ver [decisión y evidencia](docs/h1-t4-medicion-decision.md)). Revisar licencias, compatibilidad y resize real en vivo antes de adoptar otro motor. No inventar un protocolo de video.
- Control, video y entradas autenticados y cifrados mediante TLS; vinculación con identidad fijada y secretos protegidos por el sistema (DPAPI en Windows y `systemd-creds --user` en Linux). JSON para configuración no secreta. Mantener interfaces claras sin implementar los roles futuros definidos en SPEC. H6 reutiliza el vínculo TLS para el portapapeles mediante un canal independiente del motor de video.
- Distribución privada por usuario con motores compilados localmente. Mantener inventarios, licencias y avisos; conservar las restricciones de distribución de H.264 documentadas en [T19](docs/h5-t19-instalacion.md).

## Estructura y convenciones

- `apps/windows-client/`: cliente WPF y puente de video.
- `apps/linux-host/`: servicio Rust, integración Omarchy y recuperación de sesión.
- `apps/video-engine/`: parches e inventarios de Gliff.
- `protocol/`: contratos versionados sin secretos.
- `tests/integration/`: comprobadores nativos y pruebas conjuntas.
- `scripts/`: instalación, diagnóstico y mediciones.
- `docs/`: decisiones técnicas, procedimientos y evidencia; `reference/`: referencias visuales aprobadas.

Usar las convenciones nativas de cada lenguaje, mantener cambios pequeños y errores explícitos. Registrar decisiones y evidencia en `docs/`. Mantener los contratos y la documentación sincronizados. Los logs deben estar libres de secretos; conservar credenciales y capturas sensibles fuera de Git.

## Entorno, comandos e instalación

Trabajar sobre los clones nativos de Omarchy y Windows. Para las tareas de desarrollo, comprobar SO y herramientas (`hyprctl version`, `hyprctl monitors all`, `rustc --version`, `cargo --version` en Linux; `dotnet --info` en Windows). Instalar dependencias solo con autorización y según las versiones aprobadas y registradas en H1 y las tareas correspondientes. Usar hardware y sesiones gráficas nativas para la validación gráfica; WSL y máquinas virtuales no sustituyen estas pruebas.

Desde `apps/linux-host`:

```bash
cargo build --offline --locked
cargo fmt --check
cargo clippy --offline --locked --all-targets -- -D warnings
cargo test --offline --locked
```

Para la ejecución en primer plano con `cargo run --offline --locked` y socket privado de ensayo, seguir el [README del host](apps/linux-host/README.md). Allí están también los procedimientos de control local, servicio systemd y recuperación. Los comandos offline requieren la caché de dependencias disponible.

Desde `apps/windows-client` en PowerShell, con el SDK aprobado en PATH o mediante la ruta local documentada en el [README de Windows](apps/windows-client/README.md):

```powershell
dotnet restore .\PoLink.Windows\PoLink.Windows.csproj
dotnet build .\PoLink.Windows\PoLink.Windows.csproj --no-restore
dotnet run --project .\PoLink.Windows\PoLink.Windows.csproj --no-build
dotnet build .\PoLink.VideoBridge\PoLink.VideoBridge.csproj
dotnet run --project ..\..\tests\integration\t7-windows\T7.WindowsChecks.csproj -- --t18-preferences
dotnet run --project ..\..\tests\integration\t7-windows\T7.WindowsChecks.csproj -- --clipboard-check
```

`dotnet test` sobre el proyecto WPF carece de suite unitaria. Ejecutar los comprobadores pertinentes de `tests/integration/` según cada tarea. Construir y probar el motor Linux y Windows con los comandos Cargo del [README del motor](apps/video-engine/README.md), respetando las fuentes y parches fijados.

Los comandos de instalación, actualización y desinstalación privada (`scripts/install-linux.sh`, `scripts/install-windows.ps1`, `scripts/install-omarchy-plugin.sh`) están documentados en [T19](docs/h5-t19-instalacion.md) y los README de cada aplicación. Conservar la identidad del host, el vínculo DPAPI y las preferencias. Preparar recuperación local independiente según [T16](docs/h4-t16-recuperacion.md) antes de las pruebas disruptivas y coordinar cierre seguro de la sesión habitual antes de actualizar las instalaciones. No instalar servicios privilegiados ni alterar permanentemente la energía o los monitores sin autorización.

## Trabajo entre equipos

- Una sesión activa de implementación por vez. Las tareas Linux se validan en Omarchy, las Windows en la PC gamer y las de entorno Ambos requieren evidencia nativa de los dos equipos.
- Antes de cambiar de equipo, validar los cambios y registrar evidencia y estado en TASKS.md. Comprobar rama, árbol (`git status --short`) y referencia (`git rev-parse HEAD`) en ambos clones. Sincronizar con `git pull --ff-only` tras autorización y con el árbol de destino limpio. Si existen cambios sin sincronizar, detener el traslado y resolverlo con el usuario.
- Automatizar por SSH todas las operaciones autorizadas posibles en la otra PC o notebook, incluidas verificaciones, compilaciones y pruebas nativas. Usar las identidades SSH fijadas y comprobación estricta del host descritas en [entorno de desarrollo](docs/entorno-desarrollo.md) y [SSH de desarrollo](docs/ssh-desarrollo.md). Pedir intervención manual solo cuando sea técnicamente necesaria (acceso físico o privilegios interactivos, por ejemplo).
- En pruebas conjuntas registrar versiones, commit y hashes de ambos binarios utilizados. Conservar la evidencia de ambos equipos y asegurar que esté disponible para las revisiones independientes.
