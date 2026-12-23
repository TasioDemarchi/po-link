# po-link — DESIGN.md

Estado: diseño visual V1 aprobado por el usuario en Stitch y consolidado para el prototipo nativo WPF de H5/T17, adelantado excepcionalmente. SPEC.md prevalece sobre este documento. La aprobación visual y esta implementación simulada no cierran H5 ni las revisiones anteriores.

## Referencias aprobadas

Proyecto Stitch [Po-Link Remote Desktop](https://stitch.withgoogle.com/projects/12138647453463972417), recuperado mediante MCP. En `reference/` se conservan los HTML exportados por el usuario (`code.html`), el HTML original recuperado del MCP (`stitch.html`) y capturas realizadas al renderizar esas referencias (`preview.png`). La API de Stitch no entregó recursos de captura individuales; los PNG son renderizados de los HTML recuperados. Las variantes de estado se encuentran en dichos HTML.

| Pantalla | Referencia visual | ID de Stitch |
|---|---|---|
| Inicio compacto | [Preview](reference/inicio_compacto_560_380/preview.png) · [HTML](reference/inicio_compacto_560_380/stitch.html) | `node_2554116771680279401` |
| Vinculación | [Preview](reference/vinculaci_n_de_dispositivo/preview.png) · [HTML](reference/vinculaci_n_de_dispositivo/stitch.html) | `node_7998418213138001850` |
| Configuración | [Preview](reference/configuraci_n/preview.png) · [HTML](reference/configuraci_n/stitch.html) | `node_10166557128358440524` |
| Sesión ultrawide | [Preview](reference/sesi_n_remota_ultrawide/preview.png) · [HTML](reference/sesi_n_remota_ultrawide/stitch.html) | `node_11804358843318592874` |
| Sesión vertical | [Preview](reference/sesi_n_remota_vertical/preview.png) · [HTML](reference/sesi_n_remota_vertical/stitch.html) | `node_8881921358379001088` |

Los selectores de previsualización «Estado», «Paso» y «Simular estado (preview)» se excluyen de la aplicación. Los escenarios se pueden elegir mediante argumentos de ejecución del prototipo, mientras las acciones visibles corresponden a las de las pantallas aprobadas.

## Dirección visual
Aplicación desktop nativa Windows para controlar Omarchy por LAN. Debe sentirse como una ventana local, no como un dashboard. Referencias: Linear y Kanagawa oscuro. Densidad moderada, sin ilustraciones, gradientes ni decoración. Priorizar el escritorio remoto sobre el chrome de la aplicación.

## Tokens visuales
| Rol | Color |
|---|---|
| Fondo | Sumi Ink `#1F1F28` |
| Superficie seleccionada | Wave Blue `#223249` |
| Texto principal | Fuji White `#DCD7BA` |
| Acción y foco | Spring Blue `#7FB4CA` |
| Éxito | Spring Green `#98BB6C` |
| Secundario decorativo | Fuji Gray `#727169` |
| Texto secundario legible | `#A6A69C` |
| Superficie baja / título | `#1A1A22` |
| Tarjeta | `#242430` |
| Superficie elevada | `#2A2A37` |
| Borde / borde tenue | `#363646` / `#2A2A37` |
| Error | `#E46876` |
| Advertencia | `#E6C384` |
| Contenedores éxito / error / advertencia | `#233022` / `#382228` / `#352E22` |

Fuji Gray no se usa para texto pequeño esencial sobre fondo oscuro. Verificar contraste WCAG AA (4.5:1 texto normal, 3:1 texto grande y controles relevantes). No comunicar estados únicamente por color.

Tipografía nativa: Segoe UI, 14 DIP cuerpo y acciones, 12 DIP metadatos, 16 DIP títulos de tarjeta, 20 DIP encabezados; Consolas 12 DIP para datos monoespaciados. Stitch usa Inter y JetBrains Mono como equivalentes web; la implementación usa las fuentes de Windows disponibles localmente. Escala de espacios 4/8/12/16/24 DIP; radios 6–8 DIP en controles; iconos lineales 16–20 DIP. Foco de teclado visible, tooltips en iconos sin etiqueta y nombres accesibles. Respetar DPI y escalado de Windows. La altura de chrome de referencia es 36 DIP.

## 1. Inicio
Referencia: 560 × 380 DIP, redimensionable. Barra de título y controles de ventana, encabezado Dispositivos con Configuración a la derecha. Tarjeta de Omarchy con nombre, insignia de disponibilidad, medio/IP de ejemplo y acción principal Conectar. Pie fijo con Vincular dispositivo y leyenda LAN. Una única sesión activa.

```text
┌─ po-link ──────────────────────── _ □ × ┐
│ Dispositivos               Configuración │
│ ┌──────────────────────────────────────┐ │
│ │ Omarchy          ● Disponible        │ │
│ │ Ethernet                 [Conectar] │ │
│ └──────────────────────────────────────┘ │
│ [+ Vincular dispositivo]                 │
└──────────────────────────────────────────┘
```

Ajuste T20: el inicio permite abrir Dispositivos disponibles también cuando existe un vínculo, con descubrimiento e IP manual y verificación TLS previa al acceso. Cada tarjeta vinculada incluye una tuerca junto a Conectar, accesible como «Configurar conexión». Abre una vista propia con nombre, cadencia 30/60 FPS, estado e identidad del vínculo y revocación con confirmación. Los ajustes se asocian a la identidad del dispositivo; el inicio conserva la tarjeta compacta. Estado vacío: explicar que se necesita vincular un equipo en la misma LAN. No disponible: indicar estado y permitir reintento; no inventar medio de red. Conectando: mostrar progreso indeterminado y Cancelar; evitar solicitudes duplicadas. Error: mensaje breve, causa si conocida y acción de recuperación.

## 2. Vinculación
Ventana compacta de referencia 560 × 420 DIP con descubrimiento local, selección de equipo y alternativa IP manual. Encabezado, tarjeta seleccionada Wave Blue con huella, vínculo a IP manual y acciones al pie. La espera muestra una tarjeta con destino, IP, huella, progreso y texto de expiración. Estados: buscando, sin resultados, esperando autorización, rechazado/expirado y vinculado. El resultado muestra un contenedor de éxito o error y acción de recuperación. La implementación actual demuestra esas transiciones con datos simulados. La futura lógica únicamente mostrará éxito tras verificar identidad y autorización. Cancelar devuelve al inicio. No cuentas externas ni acceso por Internet.

## 3. Configuración
Configuración general compacta, con volver al inicio y dos tarjetas independientes: conexión automática mediante interruptor y overlay con selección segmentada Oculto / Básico / Detallado. La configuración del dispositivo se abre mediante su tuerca e incluye revocación del vínculo mediante confirmación inline y acción destructiva de color error. La preferencia y revocación del prototipo son cambios de memoria limitados a datos de ejemplo. Si se revoca durante una sesión real, la futura lógica debe finalizar el acceso de forma segura. Sin ajustes de gaming, audio ni opciones administrativas corporativas en V1.

## 4. Sesión remota
```text
┌─ po-link · Omarchy ─── [Opciones ▾] _ □ × ┐
│┌────────────────────────────────────────┐│
││ Escritorio Linux                       ││
││                                        ││
││ IDE / terminal / aplicaciones          ││
││                           RTT 4 ms     ││
││                           60 FPS       ││
│└────────────────────────────────────────┘│
└──────────────────────────────────────────┘
```

El escritorio ocupa toda el área cliente disponible. Opciones y Desconectar accesibles desde el chrome local sin barra permanente de la aplicación sobre el escritorio. El escritorio de ejemplo reproduce los paneles de editor y terminal con texto monoespaciado, uno junto al otro en ultrawide (proporción 7:5) y apilados en vertical; la barra de escritorio de ejemplo mantiene su altura y los dos paneles ocupan el espacio restante. Se evita el hueco vertical del render HTML ultrawide para respetar SPEC. Overlay opcional no interactivo, discreto, situado abajo a la derecha y sin capturar entradas. Oculto: nada visible; básico: RTT y FPS; detallado: RTT, FPS, bitrate, pérdida, decodificación y resolución/frecuencia si disponibles. Los valores de referencia están marcados como simulados. Los datos reales ausentes deberán mostrarse como no disponibles. RTT no es latencia total.

Redimensionar: adaptar la resolución real del monitor virtual al área útil en píxeles físicos, no estirar la imagen. Durante transición, conservar proporciones y mostrar estado discreto si tarda; no presentar el frame anterior como resolución nueva. Probar ventana vertical, compacta y ultrawide, maximización y organización nativa. El foco local determina el envío de entradas; Alt+Tab permanece en Windows. Minimizar conserva la sesión y reduce o suspende transmisión según SPEC.md.

Reconectando: estado visible sobre el último frame claramente identificado como no actualizado (o fondo neutro), sin enviar entradas hasta restablecer la sesión; ofrecer desconectar. Error terminal: volver al inicio con causa y reintento cuando proceda. Cerrar ventana de sesión solicita desconexión segura; no confundir minimizar con desconectar. No afirmar restauración del monitor físico sin confirmación del host.

## Validación de la preview
- Inicio, vinculación, configuración y sesión mantienen jerarquía y coherencia visual.
- Estados de conexión, autorización, error y reconexión distinguibles y accionables.
- Overlay ocultable; controles locales no interfieren con el escritorio remoto.
- Layouts vertical y ultrawide ilustran reorganización del contenido, no deformación.
- Contraste, foco, escalado DPI y legibilidad comprobables en implementación; Stitch solo valida apariencia.
- Sin pantallas Linux obligatorias, múltiples sesiones, gaming, audio, archivos, cuentas ni acceso WAN.

## Implementación visual WPF

El prototipo se encuentra en `apps/windows-client/PoLink.Windows`. Usa C# y .NET 10 WPF sobre Windows, con un diccionario de recursos Kanagawa, controles reutilizables de estado y vistas Home, Pair, Settings y Session. `PreviewViewModel` contiene exclusivamente escenarios en memoria, comandos de navegación y datos de ejemplo. El chrome WPF usa `WindowChrome` y `SystemCommands` para mover, redimensionar, minimizar, maximizar, restaurar y cerrar. La ventana y las dos disposiciones del escritorio simulado responden a su tamaño en DIP; las dimensiones del área visual de sesión se muestran en píxeles físicos según el DPI de la ventana. La prueba de Snap y escalados distintos queda para la validación final nativa.

Stitch valida la dirección visual. La interfaz WPF requiere posteriormente integración y verificación de streaming, seguridad, foco remoto, recuperación y persistencia conforme a SPEC.md y TASKS.md. No se implementaron contratos ni comunicación. El SDK local autorizado 10.0.405 se usa exclusivamente para compilar esta vista; la elección definitiva de dependencias de producto permanece pendiente de H1.

Para ejecutar y explorar todas las variantes de prueba, ver [apps/windows-client/README.md](apps/windows-client/README.md).
