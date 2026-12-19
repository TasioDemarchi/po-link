# po-link — Especificación V1

## Objetivo y problema
Unificar el espacio de trabajo del usuario: acceder desde su PC gamer Windows a su notebook personal Omarchy (Arch Linux, Hyprland/Wayland), sin mover periféricos ni abandonar el juego entre partidas. Mantener la sesión Linux existente, no crear una sesión independiente. Monitor Windows de referencia: 3440×1440.

## Alcance (tres funciones)
1. **Conexión local segura:** vincular una notebook con autorización explícita; reconectar en un clic o automáticamente al abrir el cliente si ya está vinculada. Ethernet, Wi-Fi y conexión mixta en LAN, sin Internet, cuentas externas ni hardware adicional. Descubrimiento local con alternativa de IP manual. Revocar vínculo; rechazar equipos no autorizados.
2. **Monitor virtual interactivo:** ventana Windows libremente movible, redimensionable, maximizables y compatible con organización nativa. Ajustar la resolución del monitor virtual al área útil en píxeles, no estirar una imagen fija. Mantener nitidez, proporciones y correspondencia de coordenadas. Teclado y mouse controlan Linux solo con foco; Alt+Tab permanece local; liberar teclas/botones al perder foco. Overlay opcional oculto/básico/detallado: RTT entre equipos, FPS y, si disponibles, bitrate, pérdida y tiempos de decodificación. No confundir RTT con latencia total.
3. **Continuidad:** crear monitor virtual en la sesión Hyprland existente, trasladar workspaces y desactivar panel físico sin modificar permanentemente su configuración. Mantener aplicaciones abiertas al minimizar, reducir o suspender transmisión sin perder sesión. Restaurar configuración y workspaces al desconectar o perder enlace. Servicio disponible al iniciar sesión; prevenir suspensión por tapa mientras esté habilitado, restaurar política original al detenerlo. Notebook encendida, sesión iniciada, preferentemente alimentada. No despertar equipos.

## Seguridad y recuperación
Acceso autenticado y cifrado de control, video y entradas; verificar identidad del par y almacenar secretos con mecanismos seguros del sistema. Sin exposición WAN, apertura automática de puertos ni credenciales en logs. Privilegios mínimos; no desactivar protecciones del sistema. Una sesión remota activa. Crear y verificar salida virtual antes de desactivar panel físico; restaurar salida física antes de eliminar virtual. Recuperación local y watchdog ante caída del cliente, servidor o red; considerar tapa cerrada y bloqueo de sesión. No prometer restauración si el sistema operativo está caído: verificar recuperación al reiniciar servicio/sesión. No persistir cambios de monitor irreversibles. Definir tratamiento seguro de bloqueo antes de habilitar acceso desatendido.

## Aceptación y métricas
- Conectar por Ethernet y Wi-Fi en el Deco existente, incluso con WAN desconectada; rechazar cliente no vinculado y comprobar revocación.
- Redimensionar repetidamente durante sesión activa (incluyendo formatos ultrawide y verticales razonables), comprobar resolución real, texto legible, ausencia de deformación y coordenadas correctas. Si hay límites de dimensiones/alineación del encoder, declararlos y minimizar su efecto.
- Abrir IDE/terminal/navegador, trasladar workspaces, cerrar tapa, alternar foco con juego, minimizar y reconectar; mismas aplicaciones y datos, sin entradas retenidas.
- Probar desconexión voluntaria, corte de red y terminación de procesos; recuperar pantalla física y política energética cuando corresponda, sin perder aplicaciones.
- Objetivos iniciales sobre Ethernet: conexión vinculada <5 s, latencia total de interacción <30 ms, 60 FPS en movimiento, adaptación <1 s tras finalizar resize, impacto en FPS del juego <5%. Medir con resolución, carga, hardware y método registrados; comparar juego local con/sin sesión minimizada y visible. Medir RTT aparte; si no se puede medir latencia total, declarar evidencia insuficiente. Wi-Fi soportado, sin prometer idénticas métricas. Objetivos sujetos a evidencia H1; no rebajarlos sin autorización.
- Overlay desactivable y no intrusivo; datos reales, no estimaciones presentadas como mediciones.

## Diseño
Aplicación desktop Windows, modo oscuro Linear + Kanagawa. Sumi Ink #1F1F28 fondo, Wave Blue #223249 superficies, Fuji White #DCD7BA texto principal, Spring Blue #7FB4CA acción, Spring Green #98BB6C estado, Fuji Gray #727169 secundario (ajustar contraste para legibilidad). Densidad moderada, sin decoración. Inicio compacto: dispositivos vinculados, estado y medio de red si conocido, conectar/vincular, configuración. Durante sesión: escritorio remoto ocupa área útil, controles nativos, overlay opcional y desconexión. Estados de conexión, error, reconexión y autorización. Servicio Linux sin interfaz gráfica obligatoria en V1; autorización local segura.

## Fuera de alcance
V1.1: bidireccionalidad, Windows como servidor, Linux como cliente, notebook laboral (requiere autorización), múltiples sesiones. V2: gaming remoto, 120 FPS, audio y optimización mesh. Después: portapapeles compartido, archivos, Wake-on-LAN y otros entornos Linux. No construir protocolo de video propio si existe alternativa viable.

## Éxito y decisión
En siete días desde inicio de H1 decidir continuar o replantear según evidencia de resolución dinámica, sesión original, recuperación y rendimiento. Si no hay evidencia suficiente, no avanzar automáticamente. Meta orientativa de V1: cuatro semanas desde inicio, condicionada a H1. Éxito práctico: usar el producto entre partidas y para proyectos sin segunda estación física; validar durante una semana de uso habitual tras instalación (propuesta de medición). Si no resulta más cómodo que alternativas existentes, replantear o abandonar. No adquirir hardware para validar inicialmente.
