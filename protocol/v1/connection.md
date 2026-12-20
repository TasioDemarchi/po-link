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
