# H2 · T6 — Cliente y descubrimiento LAN

Fecha: 2026-12-20. Base común de ambos clones `5433750bda48ae3f2413a5cc8ca0b861a187818b`. El árbol de Windows contiene el código de T6; el árbol de Omarchy se conservó limpio en esa referencia. La validación compiló una copia temporal de los archivos Rust en Omarchy, con los SHA-256 de las fuentes cotejados contra Windows.

## Implementación

Se reutiliza `hello` del [contrato V1](../protocol/v1/connection.md) con JSON, LF, versión 1 y límites de tamaño. El host conserva IPC Unix privado y habilita deliberadamente la disponibilidad de red con `--lan IPv4/prefijo`. TCP y UDP usan el puerto 48126. El anfitrión recibe broadcast UDP dirigido a su subred y responde unicast desde la IP configurada. La conexión TCP manual emplea `hello` con los mismos campos y códigos de error de T5.

El arranque normal WPF presenta el inicio sin dispositivos vinculados. La pantalla de vinculación descubre hosts en las interfaces Ethernet/Wi-Fi IPv4 privadas activas, permite seleccionar un resultado o ingresar una IP y realiza una comprobación TCP de disponibilidad. Los resultados muestran dirección, versión del servicio e identidad pendiente de verificación. La vinculación autenticada corresponde a T7. Las vistas aprobadas de T17 siguen disponibles con `--preview`.

## Validación reproducible

- Windows 26H2 build 26300, SDK .NET 10.0.405 x64, runtime de escritorio 10.0.16, PC gamer Ethernet 192.168.68.54/22.
- Omarchy nativo, Rust/Cargo 1.100.1, Ethernet 192.168.68.59/22, Wi-Fi 192.168.68.58/22. Broadcast dirigido 192.168.71.255.
- Binario Linux 0.1.0, SHA-256 `31033ff90eb51782179562280ae55eb7a2d30e5edd4e37986ac4b8f175809854`.
- DLL Windows, SHA-256 `a785725552c8aa67c0efffb33aa98dd7a1c31a86789902ebf18a9b5c554d7b67`.

Comandos ejecutados desde `apps/windows-client`, con el SDK local establecido en su README: `dotnet restore PoLink.Windows/PoLink.Windows.csproj`, `dotnet build PoLink.Windows/PoLink.Windows.csproj --no-restore`, `dotnet test PoLink.Windows/PoLink.Windows.csproj --no-build` (no existe proyecto de pruebas unitarias), `dotnet run --project PoLink.Windows/PoLink.Windows.csproj --no-build`. Build con cero advertencias y errores. UI Automation de Windows ejecutó las acciones reales de WPF e inspeccionó textos, versión e IP de los resultados.

En Omarchy, desde una copia temporal con el mismo Cargo.lock: `cargo build --offline --locked`, `cargo fmt --check`, `cargo clippy --offline --locked --all-targets -- -D warnings`, `cargo test --offline --locked`. Las cuatro pruebas existentes T5 (dos unitarias y dos de proceso) pasaron. Se verificó el `hello` TCP local Wi-Fi y ambas direcciones de escucha, así como la parada limpia del servicio. Las pruebas conjuntas utilizaron unidades transitorias de systemd de usuario con `RuntimeDirectoryMode=0700` y `RuntimeMaxSec=300`; el servicio se ejecutó con `--socket` y `--lan` de cada medio. Se autorizó localmente UFW para el puerto y origen de pruebas, con reglas explícitas de interfaz, destino y protocolo, sin apertura WAN.

## Resultados

| Medio | Descubrimiento | Comprobación del resultado | IP manual | Evidencia de ruta |
|---|---|---|---|---|
| Ethernet | Correcto, 192.168.68.59, versión 0.1.0 | Host disponible | Correcta, 192.168.68.59 | Omarchy `enp195s0` enlace 1000 Mbit/s, ruta a Windows con origen 192.168.68.59 |
| Wi-Fi | Correcto, 192.168.68.58, versión 0.1.0 | Host disponible | Correcta, 192.168.68.58 | Cable Ethernet desconectado, `ip route get 192.168.68.54` confirmó `wlp194s0` y origen 192.168.68.58. Enlace Wi-Fi 5 GHz, señal −52 dBm |

TCP Ethernet devolvió `hello`, `unsupported_version` para versión 2, `unsupported_type` para `connect` e `invalid_request` para campos adicionales. El servicio se detuvo limpiamente, quedó inactivo y el puerto se liberó. La comprobación previa con UFW cerrado agotó el plazo, y el cliente mostró ausencia de resultados y error de disponibilidad. Una IPv4 pública fue rechazada antes de conectar. Todas las pruebas positivas muestran identidad sin verificar.

Tras la prueba Wi-Fi se verificaron ambas unidades inactivas, ausencia de escuchas TCP/UDP en 48126, retiro del directorio de ejecución de Wi-Fi y árbol Git de Omarchy limpio en la referencia inicial. La PC Windows mantuvo su Ethernet durante las dos pruebas. Los casos positivos se ejecutaron sobre el mismo binario Linux y la misma DLL WPF.

El usuario confirmó el retiro de las cuatro reglas temporales UFW al finalizar. Con los seis casos positivos y las validaciones anteriores, T6 cumple su aceptación. T7 queda pendiente y H2 sigue en progreso.
