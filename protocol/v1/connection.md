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
