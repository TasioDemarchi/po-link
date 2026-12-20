# H2/T8 — Conexión y reconexión autorizadas

Fecha: 2026-12-20. Base inicial de T8 en ambos equipos: `8ee5b732ae00709eab747ec15b6ce003768ad161`. H1 aprobado; T5–T7 completadas. Estado T8: en progreso, implementación Windows local terminada, aceptación conjunta pendiente. El objetivo es el control seguro V1 de T7.

## Comportamiento Windows

- Al abrir sin argumentos y encontrar un vínculo DPAPI, intenta autenticar automáticamente. El inicio usa los estados Conectando, Autorizado, No disponible, Error de enlace y Sin dispositivos vinculados del diseño WPF.
- Reutiliza TLS 1.3 con nombre y huella SHA-256 fijados, token de T7 y respuesta authenticated. Una comprobación positiva permite verificar de nuevo en un clic y realiza otra comprobación cinco segundos después mientras se permanece en el inicio.
- Ante fallo de comunicación o identidad en la IP guardada, descubre direcciones LAN. Cada candidato debe superar los mismos controles TLS y autenticación. Solo entonces actualiza la IP en el vínculo DPAPI, conservando huella y token. Plazo de cada autenticación: cinco segundos; búsqueda adicional acotada a diez segundos. Si no se recupera, el inicio permite reconectar manualmente.
- Cancelar y cerrar la ventana interrumpen la operación. El rechazo unauthorized desde la identidad comprobada retira la credencial y solicita una nueva vinculación. La revocación remota también utiliza la reconexión para localizar la identidad vinculada.
- La preferencia de conexión automática persistente corresponde a T18. La apertura de escritorio remoto, video y entradas corresponde a H3. El servidor y los mensajes V1 de T7 se conservan.

## Evidencia disponible

Windows nativo build 26300, SDK 10.0.405 y Desktop Runtime 10.0.16 x64. Árbol inicialmente limpio y HEAD igual a la base. Desde la raíz:

```powershell
$dotnet = Join-Path $env:LOCALAPPDATA 'po-link\tools\dotnet-10.0.405\dotnet.exe'
& $dotnet restore apps/windows-client/PoLink.Windows/PoLink.Windows.csproj
& $dotnet build apps/windows-client/PoLink.Windows/PoLink.Windows.csproj --no-restore
& $dotnet test apps/windows-client/PoLink.Windows/PoLink.Windows.csproj --no-build
& $dotnet build tests/integration/t7-windows/T7.WindowsChecks.csproj
& $dotnet run --project apps/windows-client/PoLink.Windows/PoLink.Windows.csproj --no-build
```

Restore y ambas compilaciones exitosos con cero advertencias/errores. dotnet test devolvió 0 sin proyecto de pruebas unitarias. Apertura WPF del binario final: ventana nativa respondía, cierre normal, código 0. SHA-256 DLL WPF local: `5b2a3565b9b8324e7681dda3beaaa2ac893d9a57b26b3da5e19155323ee717f4`. Esta prueba de arranque no acredita los estados con un host vinculado.

Omarchy por SSH con BatchMode y StrictHostKeyChecking: repositorio limpio en la base, kernel 7.3.6-17-omarchy, Rust/Cargo 1.100.1, Hyprland 0.57.2, panel eDP-1 activo. Ethernet abajo y Wi-Fi 192.168.68.58/22 activo. Desde apps/linux-host:

```bash
cargo fmt --check
cargo build --offline --locked
cargo clippy --offline --locked --all-targets -- -D warnings
cargo test --offline --locked
```

Todos exitosos (4 unitarias + 2 de proceso). SHA-256 binario Linux de la base: `a668a81727805ae38f091ed928fd2f2751a05e72ba6d95ad94dddb8a5d287ab0`. Sin escuchas 48126/48127 al finalizar. No se cambió configuración, firewall, monitores ni credenciales, ni se sincronizaron cambios.

## Validación conjunta pendiente

Después de commit/push autorizado, sincronizar desde árbol limpio con pull --ff-only autorizado y confirmar el SHA final Windows/Omarchy. Recompilar ambos binarios y registrar versión, SHA-256, medio real y tiempos. Usar instancia transitoria aislada, mismo directorio de estado de prueba cifrado entre cambios de IP, reglas UFW limitadas autorizadas y recuperación documentada conforme a T7.

| Caso | Evidencia requerida |
|---|---|
| Ethernet | Vincular con autorización local y comprobar conexión en WPF; cerrar/abrir cliente e iniciar autenticación automáticamente; medir duración hasta Autorizado (objetivo Ethernet <5 s). |
| Wi-Fi | Cambiar a Wi-Fi con Ethernet desconectado y reiniciar host en la nueva IP con el mismo estado; verificar redescubrimiento, TLS y actualización de IP sin nuevo consentimiento; repetir sentido inverso. |
| Sin WAN | Desconectar físicamente WAN del Deco manteniendo LAN; verificar autenticación, reinicio y reconexión, restaurar WAN tras prueba. |
| Pérdida del host | Detener host, observar No disponible/error y reintentar luego de reiniciar; probar cancelación durante búsqueda y cierre sin falso éxito. |
| Negativas | Pin distinto, token inválido y revocado, control no autorizado y protocolo incompatible; verificar que ningún anuncio sustituye identidad y que revocar retira vínculo. Repetir pruebas T7 pertinentes. |
| Limpieza | Revocar vínculo de prueba, detener unidad, retirar estado temporal y reglas UFW autorizadas, verificar puertos y árbol limpio, conservar configuración previa. |

Con una vinculación de prueba guardada, el comprobador existente admite una IP anterior y la IP esperada actual para probar redescubrimiento sin alterar el almacenamiento:

```powershell
& $dotnet run --project tests/integration/t7-windows/T7.WindowsChecks.csproj -- --reconnect-from 192.168.68.59 192.168.68.58
```

Ejecutar con el host accesible por Wi-Fi y la dirección anterior fuera de servicio; invertir direcciones para Ethernet. Verificar persistencia real de la nueva IP también desde WPF. El comprobador se compiló, pero la prueba requiere la instancia vinculada y queda pendiente.

Al satisfacer esta matriz, actualizar TASKS y preparar revisión independiente obligatoria de H2 desde la base H2 `273b56f1afefb66f417874359b6724fea6d3e45b` hasta objetivo exacto. Detenerse antes de H3.
