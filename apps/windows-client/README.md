# Cliente Windows de po-link

Cliente nativo WPF con descubrimiento y comprobación de disponibilidad LAN de H2/T6. Conserva las pantallas simuladas aprobadas de H5/T17 como escenarios de previsualización. La identidad del host descubierto queda pendiente de verificación y la vinculación corresponde a T7.

## Compilar y ejecutar

Desde `apps/windows-client`, con el SDK .NET 10.0.405 x64 autorizado e instalado localmente durante esta prueba:

```powershell
$dotnet = Join-Path $env:LOCALAPPDATA 'po-link\tools\dotnet-10.0.405\dotnet.exe'
& $dotnet --info
& $dotnet restore .\PoLink.Windows\PoLink.Windows.csproj
& $dotnet build .\PoLink.Windows\PoLink.Windows.csproj --no-restore
& $dotnet run --project .\PoLink.Windows\PoLink.Windows.csproj --no-build
```

Si el SDK ya está disponible en PATH, se puede usar `dotnet` directamente. El proyecto no requiere paquetes NuGet externos.

## Descubrir un host T6

Iniciar sin argumentos, seleccionar Vincular dispositivo y esperar la búsqueda automática. Los resultados se identifican por IP y versión del servicio. Comprobar equipo consulta `hello` V1 por TCP. Si el host no aparece, elegir Ingresar IP manual y Buscar equipo. El host requiere escucha LAN explícita según las instrucciones del [servicio Linux](../linux-host/README.md).

## Explorar las pantallas

En el modo explícito de previsualización, la navegación del inicio, configuración, vinculación y sesión utiliza acciones simuladas. Conectar y solicitar vínculo muestran progreso previo al cambio de estado ficticio. Para ver un estado estable sin agregar controles de previsualización a la interfaz, iniciar una vista por argumento:

```powershell
& $dotnet run --project .\PoLink.Windows\PoLink.Windows.csproj --no-build -- --preview session-vertical --overlay detailed
```

| Grupo | Valores admitidos de `--preview` |
|---|---|
| Inicio | `home`, `home-available`, `home-connecting`, `home-unavailable`, `home-error`, `home-empty` |
| Vinculación | `pair`, `pair-discovery`, `pair-manual`, `pair-waiting`, `pair-error`, `pair-linked`, `pair-empty` |
| Configuración | `settings`, `settings-revoke` |
| Sesión | `session`, `session-wide`, `session-vertical`, `session-reconnecting`, `session-error` |

`--overlay hidden|basic|detailed` permite elegir la vista del overlay al iniciar. También se puede cambiar desde Configuración u Opciones de sesión. Todos los indicadores de video y red son valores de ejemplo, señalados como simulados. Al cambiar el tamaño de la ventana, se reorganizan los paneles del escritorio de ejemplo y se actualiza la dimensión indicada en la vista.

El código y las referencias de diseño se describen en [DESIGN.md](../../DESIGN.md). Todavía no existe un proyecto de pruebas unitarias de Windows. Las verificaciones T6 se documentan en TASKS.md.
