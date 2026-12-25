# Contrato de conexión local V1

Estado: implementado en H2/T5. Versión del protocolo: entero `1`, independiente de la versión del binario.

## Transporte y framing

T5 utiliza un socket Unix de flujo (`AF_UNIX/SOCK_STREAM`) dentro del directorio de ejecución privado del usuario. El servicio systemd usa `%t/po-link/control.sock`, con directorio 0700, propietario igual al usuario del proceso y socket 0600. El acceso al socket se limita al usuario local mediante permisos del sistema operativo.

Cada conexión admite una solicitud JSON codificada en UTF-8, terminada por LF (0x0A), y una respuesta JSON terminada por LF. El servidor cierra la conexión tras responder. El límite de solicitud es 4096 bytes de JSON, sin contar LF. El plazo de recepción es de dos segundos desde que el servidor acepta la conexión. No se envían eventos espontáneos.

El contrato actual sirve para comprobar disponibilidad local. T6 definirá descubrimiento y transporte de red; T7 incorporará identidad, autorización y cifrado antes de conceder acceso remoto. Una respuesta exitosa de T5 no concede autorización de sesión.

## Solicitud y respuesta

Solicitud de comprobación de disponibilidad:

```json
{"version":1,"type":"hello"}
```

Campos obligatorios: `version` (entero sin signo de 32 bits), `type` (cadena). Se rechazan campos adicionales o duplicados.

Respuesta de un host T5:

```json
{"version":1,"type":"hello","host_version":"0.1.0","state":"idle","streaming_available":false}
```

- `host_version`: versión del binario.
- `state`: `idle`, único estado disponible en T5.
- `streaming_available`: booleano, actualmente `false`.

Las respuestas pueden ordenar los campos JSON de cualquier manera. El cliente verifica la versión antes de interpretar el resto del mensaje.

## Errores

```json
{"version":1,"type":"error","code":"unsupported_version"}
```

| Código | Condición |
|---|---|
| `invalid_request` | JSON inválido, incompleto, esquema incorrecto o EOF antes de LF. |
| `unsupported_version` | Versión válida numéricamente, pero distinta de 1. |
| `unsupported_type` | Tipo de solicitud desconocido en V1. |
| `request_too_large` | Más de 4096 bytes antes de LF. |
| `request_timeout` | No llega LF dentro del plazo de recepción. |

El cierre de transporte o la ausencia de respuesta indican fallo de comunicación. Ante una versión incompatible, el consumidor debe detener la negociación. Los errores tienen códigos estables y no incluyen el contenido recibido.

Las futuras extensiones de conexión deben documentar sus mensajes y compatibilidad. La apertura de sesiones, vinculación, red y streaming se definen en las tareas correspondientes.

## Transporte LAN T6

La disponibilidad reutiliza hello V1 y framing LF. El host habilita explícitamente la escucha de desarrollo con --lan IPv4/prefijo RFC1918. Puerto provisional 48126: UDP broadcast dirigido a la subred para descubrimiento y respuesta unicast desde la IP del host; TCP unicast para IP manual y confirmación. UDP descarta mensajes inválidos o incompatibles; TCP conserva los errores y plazos de T5. El cliente busca en interfaces Ethernet/Wi-Fi IPv4 privadas conectadas, con plazos de tres segundos UDP y cuatro segundos TCP. La identidad permanece sin verificar; T7 incorporará autenticación y cifrado.

## Control seguro T7

Al proporcionar `--state-dir` junto con `--lan`, el host habilita TCP 48127 en la IP privada indicada. TLS 1.3 es obligatorio, con certificado autofirmado cuya SAN es `po-link-host` y huella SHA-256 validada fuera del anuncio de disponibilidad. El cliente obtiene la huella de la terminal local de Omarchy, la fija antes de enviar secretos y rechaza un certificado diferente. El puerto 48126 conserva exclusivamente `hello` público de T6. El puerto 48127 admite una solicitud segura por conexión y el framing JSON/UTF-8/LF de V1, sin autorización de streaming.

Todos los mensajes contienen `version: 1` y `type`. `pair` exige `pair_code` (16 bytes representados por 32 caracteres hexadecimales) y `client_token` (32 bytes representados por 64 caracteres hexadecimales). `authenticate` y `revoke` exigen únicamente `client_token` como campo adicional. Las respuestas exitosas contienen solo `version` y `type`, con tipos `paired`, `authenticated` y `revoked`. El token es generado aleatoriamente en Windows; el host guarda solo su hash SHA-256. El código de consentimiento aleatorio se utiliza una vez, caduca a los 120 segundos, se reemplaza mediante una nueva autorización y se invalida al revocar.

Un proceso del mismo usuario puede obtener consentimiento o administrar el vínculo exclusivamente por el socket Unix privado. `pair_prepare` responde con `type: "pair_prepared"`, `fingerprint`, `pair_code` y `expires_in`; `pair_status` devuelve `fingerprint` y `linked`; `pair_revoke` devuelve `revoked`. Los comandos locales no están disponibles en los puertos de red. Cuando existe un vínculo activo se rechaza emitir un nuevo código hasta que se revoque.

Errores adicionales: `pairing_denied` (código inválido, ausente o caducado), `already_linked` (existe vínculo), `unauthorized` (credencial ausente, inválida o revocada), `storage_error` (fallo al persistir el estado). La autenticación solo se considera correcta tras respuesta TLS `authenticated`. T7 protege y verifica el control; la integración de los canales de video y entradas corresponde a H3.

## Reconexión T8

El cliente repite authenticate V1 por TLS 1.3 al abrirse con un vínculo guardado, a petición del usuario y cada cinco segundos mientras el inicio indica autorización. Cada comprobación conserva el framing y cierre de T7. Si falla el transporte o la identidad de la dirección guardada, el cliente intenta el descubrimiento T6 durante una búsqueda acotada (hasta diez segundos adicionales). Los anuncios solo proponen direcciones: se verifica la huella TLS guardada antes de transmitir el token y se exige authenticated antes de persistir la nueva dirección. Un rechazo unauthorized del host con identidad comprobada invalida el vínculo local. Una versión o respuesta de control incompatible detiene la negociación con ese endpoint. La cancelación descarta el intento. Tras un fallo sin recuperación, el usuario puede reconectar en un clic. No se agregan mensajes ni cambios al servidor T7.

## Canal de video T9

La solicitud `video_open` usa TCP 48127, TLS 1.3 y la misma identidad y token vinculados en T7. Contiene exactamente `version: 1`, `type: "video_open"`, `client_token` y `max_fps` (30 o 60). Una respuesta `{"version":1,"type":"video_opened"}` cambia esa conexión TLS al framing binario existente de Gliff. El motor se comunica con el proceso host mediante un socket Unix privado sin escucha LAN propia. Una segunda apertura simultánea devuelve `video_busy`. Si el motor no está configurado o no puede arrancar, devuelve `video_unavailable`. Revocar el vínculo cierra inmediatamente el transporte activo y solicita el cierre del motor. Los otros mensajes de control conservan su conexión por solicitud.

T9 configura una salida headless con VA-API y Dual420; el motor no inicia inyección de entradas ni portapapeles en este modo. El cliente entrega el flujo a Gliff Windows mediante un proceso de transporte que obtiene el vínculo DPAPI y verifica TLS antes de enviar el token. La selección del destino se limita a la dirección ya vinculada; SSH queda reservado a la administración de desarrollo.

## Canal interactivo T10

`interactive_open` comparte el mismo esquema, TLS, pin, token, caps y exclusión de sesión con `video_open`; una respuesta `interactive_opened` inicia el framing Gliff con teclado y puntero habilitados explícitamente. `video_open` conserva su comportamiento de solo video. Ambos requieren VA-API/Dual420 y mantienen el portapapeles desactivado en el motor Linux, incluso frente a mensajes de un cliente modificado. El host usa los dispositivos virtuales Wayland de Gliff en la sesión Hyprland existente y el puntero queda vinculado a su salida virtual. En una sesión interactiva el cursor Linux se compone en los cuadros capturados; el renderer oculta el cursor Win32 dentro de la imagen cuando tiene foco, y lo restaura fuera de ella. El cliente usa el mapeo de la geometría de la imagen presentada, y solicita grab con foco y acordes locales Alt+Tab/Alt+Shift+Tab. La revocación y el cierre del canal terminan la inyección y liberan los dispositivos; el comportamiento detallado frente a pérdida de foco se valida en T12.

## Minimización T15

Dentro del protocolo Gliff existente (después de `interactive_opened` o `video_opened`), la característica opcional `viewport-pause` se anuncia por el cliente y se confirma en `HelloAck` únicamente cuando el servidor po-link la admite. `Resize` con `width=0`, `height=0`, `scale=1.0` indica ausencia de viewport visible y solicita pausa de video. Un `Resize` posterior de dimensiones positivas reanuda el stream en la misma sesión y solicita un cuadro fresco con keyframe; se conserva el modo anterior si la geometría solicitada no es válida. No cambian TLS, autorización, cadencia objetivo, geometría ni perfil de color durante la pausa. Ping/Pong, revocación y terminación del canal conservan sus semánticas. El servidor libera las entradas y no inyecta eventos de tecla o puntero mientras el video está pausado. El cliente no usa el Resize reservado sin confirmación de la característica.

## Recuperación T16

El framing y los mensajes TLS/Gliff se conservan. El host configura TCP keepalive con 5 s de inactividad, intervalos de 2 s y tres sondas, y `TCP_USER_TIMEOUT` de 12 s para limitar la espera de datos sin confirmar. Los plazos dependen de la detección TCP del sistema operativo; también se aplican al viewport pausado. Tras cerrar el transporte se termina el motor y se restaura el escritorio. Una apertura durante la recuperación devuelve `video_busy`; si el watchdog no está disponible, `video_unavailable`. La credencial de vínculo y la identidad TLS permanecen válidas hasta revocación y permiten abrir otra sesión cuando se complete la restauración.

## Vinculación por aprobación local (ampliación H5 autorizada)

Se conserva TLS 1.3 con huella fijada antes de enviar secretos. La inscripción de dos instalaciones se realiza por un canal administrativo ya verificado (en el entorno privado, SSH con host key estricta). El comando Unix `pair_enroll`, únicamente disponible al usuario local y cuando no existe vínculo, genera un secreto aleatorio de 32 bytes. Responde `pair_enrolled`, `fingerprint` y `enrollment_token` en hex de 64 caracteres. La identidad Linux guarda exclusivamente SHA-256 del secreto dentro del estado cifrado existente. El cliente guarda la huella y el secreto de inscripción en `%LOCALAPPDATA%/po-link/enrollment.v1`, protegido por DPAPI CurrentUser, separado de `link.v1`. Nunca se obtiene identidad ni inscripción de anuncios LAN. Reinscribir rota el secreto e invalida consentimientos pendientes; vincular y revocar mantienen la inscripción para futuras solicitudes que requieren nueva aprobación. El flujo manual T7 sigue disponible para instalaciones sin inscripción.

Los mensajes siguientes usan el mismo puerto TLS, versión, framing, esquema cerrado y token de cliente aleatorio de 32 bytes que T7. `pair_request` lleva `client_token` y `enrollment_token`; el host valida la inscripción, acepta una solicitud a la vez y responde `pair_pending`. No persiste un vínculo. Presenta al usuario local desbloqueado una notificación con dirección de origen real, Autorizar y Rechazar. Dos solicitudes del mismo token son idempotentes, otro token recibe `pair_busy`; sin inscripción válida no se genera notificación. Una autorización manual vigente bloquea solicitudes de aprobación para evitar consentimientos simultáneos. El plazo de la solicitud es 120 s, independiente de la espera de la conexión TLS.

`pair_poll` exige únicamente `client_token`. Devuelve error `pair_pending` mientras se espera, `pairing_denied` si se rechaza, caduca o no corresponde al token de solicitud, o `paired` tras autorización local comprobada, escritorio desbloqueado y persistencia exitosa del hash del token de cliente. `pair_poll` repetido con el token ya vinculado devuelve `paired` para reconciliar respuestas perdidas. `pair_cancel` exige únicamente `client_token` y devuelve `pair_cancelled`; solo el token pendiente correspondiente puede cancelar la solicitud. Si ese token ya quedó vinculado por una carrera con el último poll, responde `already_linked`; el cliente reconcilia o revoca explícitamente al cancelar. La inscripción sola y el token pendiente no autorizan `authenticate`, `video_open` ni `interactive_open`. El host cancela el proceso de notificación al expirar, cancelar, emitir nueva inscripción local, revocar o terminar; los consentimientos pendientes no sobreviven al reinicio del host. La UI de Windows guarda el candidato DPAPI antes de solicitar, y lo retira si la cancelación o el rechazo son definitivos.

### Reconciliación de cancelaciones (corrección de revisión H5)

Windows persiste el indicador `CancellationPending` dentro de la misma credencial `link.v1` cifrada por DPAPI antes de cancelar una solicitud explícitamente (también al cerrar la ventana durante la espera). Un archivo H2 anterior sin este campo se interpreta como vínculo sin cancelación pendiente. Si la comunicación falla, el estado se conserva entre reinicios y se bloquean autenticación ordinaria, reconexión y canales de video/entradas con ese token, aunque esté habilitada la conexión automática. El cliente reintenta únicamente `pair_cancel` con la identidad fijada y el token exacto; ante `already_linked` solicita `revoke`. Solo elimina los datos locales tras `pair_cancelled`, `revoked` o rechazo `unauthorized` autenticado al revocar. Si cambia la dirección, redescubre el host verificando la misma huella, con alternativa de IP manual para la cancelación. Una respuesta perdida sin cancelación explícita conserva el candidato recuperable según H2. En Linux, antes de persistir una aprobación se verifica nuevamente su caducidad tras la consulta de bloqueo del escritorio.

## Portapapeles H6

`clipboard_open` reutiliza la conexión TLS 1.3 autenticada de 48127 y exige exactamente `version: 1`, `type: "clipboard_open"`, `client_token`. Requiere habilitación local ligada al hash del token vigente. Un cliente sin vínculo recibe `unauthorized`; un vínculo sin permiso recibe `clipboard_disabled`; una conexión de portapapeles simultánea recibe `clipboard_busy`. El socket Unix admite `clipboard_status` (`enabled` booleano), `clipboard_enable` (`clipboard_enabled`) y `clipboard_disable` (`clipboard_disabled`). Revocar o deshabilitar cierra el canal de portapapeles. El video conserva su propia conexión.

Tras la respuesta JSON `clipboard_opened` y LF, el canal cambia a frames binarios de portapapeles. Cada frame contiene un byte de tipo seguido de longitud de cuatro bytes unsigned big-endian y los bytes de contenido exactos. Tipo 0: longitud 0, ningún cambio. Tipo 1: texto UTF-8 no vacío sin NUL. Tipo 2: PNG no vacío (firma e IHDR válidos, dimensiones positivas, máximo 40 millones de píxeles). Límite 16 MiB por contenido. Tipo, longitud o contenido inválidos terminan el canal. Windows inicia enviando un frame vacío y espera otro vacío como confirmación de referencia inicial. El host solo confirma tras una captura inicial fiable o una selección explícitamente ausente, sensible o no admitida. Un fallo de captura (incluido timeout) cierra el canal antes de confirmar, y la reconexión establece una referencia nueva. Después envía una ronda por segundo (frame vacío o cambio local), y espera un único frame de respuesta antes de la siguiente. El host aplica el cambio de Windows si existe y responde vacío; en otro caso responde con el último cambio local observado, o vacío si no cambió. La copia recibida se convierte en referencia de comparación local para evitar eco. Cada extremo comprueba que el escritorio esté desbloqueado y descarta la sesión al bloquearse. No se transmiten formatos sensibles anunciados por el sistema o contenido previo a la referencia inicial. Una reconexión establece referencias nuevas. Los plazos de lectura/escritura del host son diez segundos por operación. El canal se cierra sin respuesta adicional ante error de portapapeles.

La captura Linux inspecciona los formatos MIME y solicita los bytes sobre el mismo objeto `ext_data_control_offer_v1`. Una barrera Wayland al terminar la lectura comprueba que la selección continúa referida a esa oferta. Si la oferta fue reemplazada, se terminó el dispositivo o la captura excedió el plazo de tres segundos, se descartan los bytes y se cierra el canal. Los formatos sensibles y de archivos se excluyen antes de solicitar datos. Tras una captura local fiable, una selección que excede 16 MiB o un PNG que supera 40 millones de píxeles se omite como formato no transferible; el canal continúa disponible para cambios entrantes y futuras copias. Los límites de recepción de frames siguen siendo estrictos. Los frames y el cliente Windows conservan el contrato anterior.

## Portapapeles de archivos H7 (T24/T25)

Los frames de H6 conservan su contrato. Un cliente con permiso local de archivos negocia otra conexión TLS 1.3 en el puerto existente 48127 mediante `{"version":1,"type":"clipboard_files_open","client_token":"…"}`. La respuesta `clipboard_files_opened` habilita el canal de archivos. Los errores son `unauthorized`, `clipboard_files_disabled` (requiere ambos permisos Linux) o `clipboard_files_busy` (una sola conexión de archivos). Un host anterior devuelve `unsupported_type`. El cliente continúa usando H6 en ese caso. El cliente comprueba su propio consentimiento, desbloqueo e identidad TLS fijada, igual que H6. Windows conserva el formato de preferencias H6; registra el consentimiento de archivos en un marcador no secreto separado, ligado al hash de la identidad TLS y del token vigente, de modo que revocar o vincular nuevamente no lo hereda.

Control local Linux V1 mediante el socket Unix privado:

- `clipboard_files_status` devuelve `enabled` efectivo, `state` (`idle`, `sending`, `receiving`, `ready`, `sent`, `cancelled`, `capacity`, `rejected`, `invalid_selection`, `error`), `transferred` y `total` en bytes.
- `clipboard_files_enable` → `clipboard_files_enabled`, requiere vínculo activo y H6 habilitado. `clipboard_files_disable` → `clipboard_files_disabled`. `clipboard_files_cancel` → `clipboard_files_cancelled`, cierra la operación sin modificar el consentimiento.
- Pausar H6 cancela el canal y hace que el permiso de archivos quede inactivo hasta reactivar H6. Revocar elimina el consentimiento de archivos. Una nueva vinculación requiere activación explícita aunque se reutilice el token.

### Framing y rondas

Después de la respuesta JSON inicial y LF, cada frame consta de un byte de tipo, cuatro bytes de longitud unsigned big-endian y exactamente esa cantidad de bytes. Tipo 1, JSON UTF-8 de 1 a 65.536 bytes. Tipo 2, bytes de archivo de 1 a 262.144 bytes. Se rechazan los tipos, tamaños, campos JSON o transiciones inválidos. Timeout de diez segundos por frame completo. No se comprimen los contenidos.

Antes de la disponibilidad, Windows envía `{"type":"hello"}`. Linux establece una referencia fiable de la selección actual y responde `{"type":"ready"}`. Ningún extremo envía selecciones anteriores a esa referencia. Windows inicia una ronda por segundo cuando no hay transferencia activa con `{"type":"poll"}` o un `offer` para una nueva selección propia. Si Windows consulta, Linux devuelve `idle` o una oferta de su selección nueva. Si Windows ofrece archivos, su oferta tiene precedencia sobre una selección Linux todavía no enviada en esa ronda. No se intercalan nuevas rondas del canal de archivos durante una transferencia. Las rondas H6 siguen funcionando en su canal independiente.

La oferta tiene esta estructura (ejemplo de datos sintéticos):

```json
{"type":"offer","id":"0123456789abcdef0123456789abcdef","files":[{"name":"ejemplo.md","size":12},{"name":"vacio.txt","size":0}]}
```

El ID son 32 dígitos hexadecimales minúsculos generados por el emisor. La lista contiene de 1 a 100 archivos regulares, máximo 1 GiB sumado (`1073741824` bytes). Tamaños enteros no negativos, se admiten archivos vacíos. Los nombres son componentes base UTF-8 portables de hasta 255 bytes y 255 unidades UTF-16, sin rutas, separadores, caracteres de control, nombres reservados Windows, sufijos de espacio/punto ni colisiones ignorando mayúsculas. El receptor valida el manifiesto y reserva espacio en su caché antes de responder `{"type":"accept"}` o `{"type":"reject","reason":"invalid_manifest"}` (también `capacity` o `unavailable`). Un rechazo previo a aceptar permite continuar las rondas. El ID remoto nunca se usa como ruta local.

Para una oferta aceptada el emisor y receptor intercambian:

1. Por cada archivo, en orden del manifiesto, el emisor envía frames tipo 2 de exactamente `min(262144, bytes_restantes)`. El receptor contesta `{"type":"continue"}` tras escribir cada bloque y comprobar que la operación sigue vigente. Un archivo vacío omite los bloques.
2. El emisor envía `{"type":"file_end","sha256":"…"}` con los 64 dígitos hexadecimales minúsculos del SHA-256 de los bytes del archivo. El receptor verifica el hash y responde `continue` después de sincronizar el archivo. El emisor comprueba tamaño, identidad y vigencia del archivo abierto, incluso después de la lectura.
3. Tras todos los archivos, el emisor comprueba nuevamente la selección y el origen y envía `{"type":"finish"}`. El receptor verifica vigencia, consentimiento, integridad y disponibilidad del lote completo, publica las referencias locales y responde `{"type":"complete"}`. Una confirmación perdida no vuelve a ejecutar la operación al reconectar.

Tras aceptar, un error de integridad, cambio de selección, bloqueo, pausa, cancelación, error de disco o de protocolo termina el canal y retira los parciales. No se reanuda por offset. La siguiente conexión toma una referencia nueva, de modo que el usuario puede volver a copiar. La comprobación de vigencia es local y se realiza antes de cada bloque y de la publicación. El cliente Windows coordina los inicios de ronda y la publicación H6/archivos con una compuerta de exclusión breve y las referencias de secuencia de ambos canales. H6 conserva una copia local de archivos pendiente de su ronda H7; H7 difiere la consulta de archivos mientras una nueva selección ordinaria Windows espera su ronda H6. Comprueba la secuencia Win32 antes de cada bloque y de publicar. Las rondas H6 continúan durante el intercambio de bloques. Una selección nueva de cualquiera de los canales invalida la transferencia pendiente. Los archivos publicados por po-link no se reenvían automáticamente. La nueva copia explícita del usuario sí genera una nueva selección.

El servicio Linux limita inicialmente el flujo a 8 MiB/s por canal mediante bloques y contrapresión; en T27 se medirá y ajustará en función del video y la LAN. Mantiene la caché en `clipboard-files` bajo el directorio de estado privado de la identidad, con máximo 2 GiB, 128 lotes y 1000 archivos para acotar también el consumo de metadatos. Los archivos y directorios tienen permisos 0600/0700. Se elimina el estado parcial al iniciar y se recolectan los lotes completos después de 24 horas de quedar sin referencia activa, comprobadas las políticas de consentimiento y desbloqueo. Si no puede inspeccionarse la selección de forma segura, se aplaza la eliminación de los lotes completos. El origen Wayland publica `text/uri-list`, `x-special/gnome-copied-files` con intención `copy` y un marcador local por operación para evitar eco. Las selecciones `cut`, sensibles o con formatos de corte desconocidos se omiten. H6 sigue excluyendo las selecciones de archivos antes de solicitar texto o PNG.
