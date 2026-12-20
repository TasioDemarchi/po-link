# Cliente Windows — vista visual de po-link

Prototipo nativo WPF de H5/T17 adelantado por autorización excepcional. Usa únicamente datos simulados en memoria; no inicia SSH, descubrimiento, vinculación real, streaming ni operaciones sobre monitores de Omarchy. No guarda preferencias ni claves.

## Compilar y ejecutar

Desde `apps/windows-client`, con el SDK .NET 10.0.405 x64 autorizado e instalado localmente durante esta prueba:

```powershell
$dotnet = Join-Path $env:LOCALAPPDATA 'po-link\tools\dotnet-10.0.405\dotnet.exe'
& $dotnet --info
& $dotnet restore .\PoLink.Windows\PoLink.Windows.csproj
& $dotnet build .\PoLink.Windows\PoLink.Windows.csproj --no-restore
& $dotnet run --project .\PoLink.Windows\PoLink.Windows.csproj --no-build
```

Si el SDK ya está disponible en PATH, se puede usar `dotnet` directamente. La versión de SDK definitiva del producto queda pendiente de H1. El proyecto no requiere paquetes NuGet externos.

## Explorar las pantallas

La navegación del inicio, configuración, vinculación y sesión utiliza acciones simuladas. Conectar y solicitar vínculo muestran progreso previo al cambio de estado ficticio. Para ver un estado estable sin agregar controles de previsualización a la interfaz, iniciar una vista por argumento:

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

El código y las referencias de diseño se describen en [DESIGN.md](../../DESIGN.md). Todavía no existe un proyecto de pruebas de lógica ni un flujo de integración con Linux; las verificaciones del alcance visual son la compilación y la apertura e inspección de las ventanas WPF.
