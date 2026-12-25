# Cliente Windows de po-link

Cliente nativo WPF con descubrimiento y comprobación de disponibilidad LAN de H2/T6 y vinculación autenticada TLS 1.3 de T7. Integra el inicio WPF con el motor nativo de escritorio remoto de H3/H4. Las pantallas simuladas aprobadas se conservan en el modo explícito de previsualización.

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

## Vincular y revocar T7

Comprobar el equipo y seleccionar Vincular equipo. En Omarchy, solicitar `pair_prepare` por el socket Unix privado según el README del host, e ingresar la huella SHA-256 y el código de autorización local de 120 s en la aplicación. Seleccionar Autorizar vínculo. El éxito requiere TLS 1.3 con la huella comprobada y el consentimiento válido. La credencial se guarda mediante DPAPI de usuario.

Al reiniciar la aplicación, T8 comprueba automáticamente el vínculo DPAPI. El inicio muestra Autorizado únicamente tras autenticar con TLS 1.3. Si la dirección anterior falla, busca otros anuncios LAN y solo guarda una nueva IP después de comprobar la misma huella y token. Mientras el inicio está autorizado, repite la comprobación cada cinco segundos. Si falla la reconexión, permite reintentar en un clic. Cancelar detiene el intento en curso. En la tuerca del dispositivo, Revocar vínculo requiere confirmación, localiza al host autorizado, revoca la credencial y elimina el vínculo local.

El cliente admite una sola instancia operativa por usuario de Windows. Una segunda apertura informa que no pudo reservar el acceso exclusivo y sale antes de leer el vínculo. Las vistas explícitas de previsualización pueden abrirse independientemente. En No disponible o Error de enlace, el campo de IP de reconexión permite comprobar una dirección privada manualmente usando el vínculo existente; la dirección solo se guarda después de autenticar el mismo certificado y token. Si la identidad autenticada rechaza el token, se retira el vínculo como en la reconexión automática.

## Abrir el escritorio remoto

Configurar las rutas absolutas a los ejecutables aprobados de Gliff y PoLink.VideoBridge mediante PO_LINK_VIDEO_CLIENT y PO_LINK_VIDEO_BRIDGE, y DOTNET_ROOT si el SDK está fuera de PATH. Construir el motor con todos los parches hasta T17 según [el README del motor](../video-engine/README.md). Seleccionar 30 o 60 FPS en el inicio y Conectar. El cliente vuelve a autenticar el vínculo fijado antes de iniciar el renderer. La ventana nativa toma el escritorio y permite redimensionar, maximizar y minimizar; al cerrarla se vuelve al inicio. El motor conserva su conexión segura, manejo de entradas, métricas y recuperación H3/H4. La modalidad del overlay se elige en Configuración para la siguiente apertura y puede alternarse desde el control de estadísticas o elegirse en el menú de sistema de la sesión. Cada sesión comienza con escala remota de 125%, conservada en las solicitudes de resize. El renderer mantiene píxeles nativos y acepta pequeños márgenes de alineación. Desde T18, las preferencias de conexión se guardan por usuario en `%LOCALAPPDATA%\po-link\preferences.v1.json`. Por defecto: 60 FPS, overlay básico y conexión automática deshabilitada. Activarla en Configuración abre el escritorio al iniciar tras autenticar el vínculo; cerrar la sesión regresa al inicio. Los cambios de overlay dentro del renderer también se conservan. Revocar el vínculo mantiene las preferencias y retira la credencial DPAPI.

## Explorar las pantallas

En el modo explícito de previsualización, la navegación del inicio, configuración, vinculación y sesión utiliza acciones simuladas. Conectar y solicitar vínculo muestran progreso previo al cambio de estado ficticio. Para ver un estado estable sin agregar controles de previsualización a la interfaz, iniciar una vista por argumento:

```powershell
& $dotnet run --project .\PoLink.Windows\PoLink.Windows.csproj --no-build -- --preview session-vertical --overlay detailed
```

| Grupo | Valores admitidos de `--preview` |
|---|---|
| Inicio | `home`, `home-available`, `home-connecting`, `home-unavailable`, `home-error`, `home-empty` |
| Vinculación | `pair`, `pair-discovery`, `pair-manual`, `pair-waiting`, `pair-error`, `pair-linked`, `pair-empty` |
| Configuración general | `settings` |
| Configuración de conexión | `device-settings`, `settings-revoke` |
| Sesión | `session`, `session-wide`, `session-vertical`, `session-reconnecting`, `session-error` |

`--overlay hidden|basic|detailed` permite elegir la vista del overlay al iniciar. También se puede cambiar desde Configuración u Opciones de sesión. Todos los indicadores de video y red son valores de ejemplo, señalados como simulados. Al cambiar el tamaño de la ventana, se reorganizan los paneles del escritorio de ejemplo y se actualiza la dimensión indicada en la vista.

El código y las referencias de diseño se describen en [DESIGN.md](../../DESIGN.md). Todavía no existe un proyecto de pruebas unitarias de Windows. Las verificaciones T6 se documentan en TASKS.md.

## Instalación privada (T19)

Usar [el procedimiento T19](../../docs/h5-t19-instalacion.md) con el motor local compilado según las versiones aprobadas. El acceso directo po-link configura las rutas del motor y puente automáticamente y conserva los datos de usuario al desinstalar/reinstalar.

### Vinculación por aprobación local

Con la inscripción segura completada durante la instalación ([procedimiento H5](../../docs/h5-vinculacion-aprobacion-local.md)), seleccionar y comprobar Omarchy, pulsar Vincular equipo y aceptar el aviso local en la notebook. La identidad TLS se verifica con la huella inscrita. El acceso directo y la ventana WPF usan el icono propio de po-link.

Durante T20 se añadió la configuración de cada conexión mediante la tuerca de su tarjeta en el inicio. En esa vista también se consulta y revoca el vínculo. Configuración general contiene conexión automática y overlay. El nombre local (hasta 48 caracteres) y la cadencia 30/60 FPS se guardan por identidad TLS fijada, independientemente de su IP. Cada nueva identidad usa el nombre predeterminado Dispositivo y 60 FPS. El nombre se muestra en el inicio, la pestaña y el título de la próxima sesión. El esquema JSON versión 2 conserva conexión automática y overlay como preferencias generales; migra los valores anteriores de nombre y cadencia únicamente a la identidad del vínculo existente. Si no existe vínculo, se conservan solo las preferencias generales. Revocar y volver a vincular la misma identidad conserva sus ajustes. V1 mantiene una sola sesión y un vínculo activo. El renderer privado utiliza el mismo icono que WPF; reconstruirlo con el parche de identidad visual descrito en el README del motor.

Durante T20, **Dispositivos disponibles** permite consultar el descubrimiento incluso con un vínculo guardado. Comprobar un equipo y elegir Conectar vínculo guardado usa la identidad TLS y credencial existentes. Si todavía no hay vínculo, Vincular dispositivo abre la misma lista para solicitar autorización mediante el flujo seguro. La lista contiene los equipos que responden al descubrimiento; su identidad se comprueba antes de conectar.

## Portapapeles compartido H6 (T22)

En la configuración del dispositivo vinculado, activar **Portapapeles compartido**. El host Omarchy debe habilitar su permiso local. El icono de bandeja permite abrir po-link, pausar/activar el portapapeles y salir explícitamente. Al cerrar la ventana con el portapapeles activo, po-link queda en la bandeja. En Configuración general se puede activar **Iniciar con Windows** para iniciar en segundo plano sin abrir una sesión remota; usa una entrada Run del usuario actual que se retira al desinstalar. El acceso directo vuelve a mostrar la instancia ya abierta. Revocar un vínculo retira también su consentimiento de portapapeles.

El cliente utiliza el vínculo TLS fijado, detección Win32 de secuencia de portapapeles y WPF en el escritorio interactivo; en Windows el contenido remoto se incluye en el historial local si está habilitado, conforme a los límites del sistema (4 MB por elemento y 25 entradas según [Microsoft](https://support.microsoft.com/es-es/windows/apps/using-the-clipboard)), y se marca para excluirlo del roaming cloud. Admite texto UTF-8 y PNG hasta 16 MiB; formatos de archivos y contenidos marcados privados se omiten. La sincronización se detiene al bloquear el escritorio o pausar cualquiera de los extremos. No se releen ni sincronizan historiales previos. [Plan H6](../../docs/h6-portapapeles.md) y [contrato](../../protocol/v1/connection.md#portapapeles-h6).

Prueba no interactiva: `dotnet run --project ../../tests/integration/t7-windows/T7.WindowsChecks.csproj -- --clipboard-check` desde `apps/windows-client`. La opción `--clipboard-native set|check 1|2 RUTA` del mismo fixture requiere escritorio Windows desbloqueado y un archivo sintético UTF-8 o PNG; cambia o verifica el portapapeles real, sin imprimir su contenido.


## Portapapeles de archivos H7 (T26)

En la configuración del vínculo, activar **Copia de archivos** junto con el portapapeles compartido y habilitar el permiso correspondiente en Omarchy. La bandeja también permite pausar archivos y cancelar una transferencia activa. La función admite hasta 100 archivos regulares y 1 GiB por lote, con nombres portables, SHA-256 y caché privada temporal bajo `%LOCALAPPDATA%\po-link\clipboard-files`. Se mantiene el consentimiento independiente en `clipboard-files-enabled`, ligado a la identidad TLS y al token actual; la configuración de H6 conserva su esquema versión 2 y un cliente anterior puede leerla. Al revocar o vincular nuevamente se requiere una autorización de archivos nueva. El cliente publica FileDrop con intención de copiar y excluye las referencias recibidas del historial/roaming. No mueve ni elimina los archivos originales. [Contrato H7](../../protocol/v1/connection.md#portapapeles-de-archivos-h7-t24t25).

Comprobadores: `dotnet run --project ../../tests/integration/t7-windows/T7.WindowsChecks.csproj -- --file-clipboard-check` y `--file-clipboard-native set|check|cut|sensitive DIRECTORIO_SINTÉTICO` en la sesión gráfica interactiva. La opción nativa modifica o verifica el portapapeles real; usar solo datos de prueba.
