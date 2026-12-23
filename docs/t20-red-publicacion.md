# T20 — Cambio Ethernet/Wi-Fi y publicación del dispositivo

Fecha: 2026-12-21. Base Git `3eb338feb5661fac691ac53fb98bdd3233b1faad`. Corrección de incidencias reportadas por el usuario durante su validación de uso habitual.

## Diagnóstico y corrección

La instalación Omarchy tenía `PO_LINK_LAN=192.168.68.59/22` en `~/.local/lib/po-link/host.env`. Al retirar Ethernet, Linux conservó Wi-Fi en `192.168.68.58/22` y el servicio falló al iniciar por `Cannot assign requested address (os error 99)`. Se reprodujo en el journal de la unidad. Ajustar temporalmente la dirección a Wi-Fi permitió iniciar el servicio, pero Windows todavía no alcanzaba los puertos. El usuario autorizó las excepciones UFW restringidas a su PC Windows para Wi-Fi (TCP 48126/48127 a 192.168.68.58 y UDP 48126 al broadcast 192.168.71.255). Luego se verificaron los tres accesos desde Windows.

La instalación actualizada admite una lista explícita de CIDR privados en orden de preferencia:

```ini
PO_LINK_LAN=192.168.68.59/22,192.168.68.58/22
```

El host selecciona una dirección configurada que esté asignada con el prefijo correcto a una interfaz operativa. Conserva la dirección elegida mientras siga disponible. Si desaparece, finaliza por su ruta normal de limpieza de recursos y systemd reintenta tras tres segundos. La nueva ejecución verifica el watchdog y la recuperación previa de H4. Detener el servicio explícitamente cancela los reintentos. Las instalaciones con un único CIDR conservan su formato original.

El usuario autorizó publicación/ocultación manteniendo el alcance V1. El plugin tiene controles Publicar dispositivo y Ocultar dispositivo. El marcador local `discovery-hidden` queda en el directorio de estado privado y controla únicamente las respuestas de descubrimiento UDP. El servicio y la conexión por IP manual permanecen disponibles. Se conserva el protocolo hello v1, la credencial DPAPI, la identidad TLS, la autorización local de vinculación y el límite de un vínculo y una sesión activa. En Windows, Dispositivos disponibles abre la lista aun con un vínculo guardado, con selección y comprobación de disponibilidad; Conectar vínculo guardado autentica la identidad fijada antes de abrir video. Sin vínculo se accede desde Vincular dispositivo y se conserva el esquema de inscripción y consentimiento existente.

## Validación realizada

- Omarchy nativo Rust 1.100.1: `cargo fmt --check`, `cargo build --offline --locked`, `cargo clippy --offline --locked --all-targets -- -D warnings` y `cargo test --offline --locked` correctos (8 pruebas de biblioteca/binario, 3 de servicio, fixture de red de Windows ignorado según su diseño). Pruebas nuevas de selección y publicación. `bash tests/integration/omarchy-plugin-control.sh` y `omarchy plugin validate apps/linux-host/omarchy-plugin` PASS. `omarchy agent look plugin` sin errores, widget 32×30.
- Con Ethernet ausente, instalación real con ambos CIDR inició en Wi-Fi, estado vinculado. El usuario conectó el cable, se detuvo/inició el servicio mediante el control del plugin y se verificó escucha Ethernet. El usuario lo desconectó: journal 18:14:15 detección de pérdida de la dirección, 18:14:18 reintento, 18:14:19 host listo en Wi-Fi, NRestarts=1. Identidad cifrada byte por byte idéntica. Ensayo de cambio de red con sesión de video cerrada.
- Desde Windows nativo, broadcast UDP en LAN detectó Wi-Fi al publicar, no recibió respuesta al ocultar y volvió a detectarlo al publicar nuevamente. TCP 48126/48127 siguieron accesibles al ocultar. Detención e inicio real del servicio sobre Wi-Fi sin Ethernet PASS. Publicación final activa.
- Windows .NET 10.0.405: builds WPF, puente y comprobador sin advertencias/errores, preferencias por identidad PASS (12 combinaciones) y cuatro regresiones de ciclo de vida PASS. Se agregó comprobación de que un candidato con cancelación pendiente tampoco permite navegar al nuevo apartado de disponibles en el fixture P1 existente; compilación PASS, ejecución completa de ese fixture pendiente.
- Se actualizó el cliente instalado desde el checkout aislado `D:\dev\po-link-t20-network-test`, con manifiesto de integridad, enlace DPAPI, inscripción y preferencias exactos antes de iniciarlo. El usuario autorizó un ensayo remoto breve. UI Automation nativa abrió Dispositivos disponibles, descubrió la dirección Wi-Fi, comprobó el equipo, conectó con el vínculo guardado y abrió el escritorio remoto real. Estadísticas: objetivo 30 FPS, stream 1440×900, escala 125 %, cero errores de decode/drain. Cierre normal, panel eDP-1 original 2880×1800 escala 2 y DPMS activo, watchdog inactivo, temporizador de respaldo cancelado. Servicio activo y vínculo conservado. Evidencia privada `D:\dev\po-link-t20-network-evidence\LiveUI.ps1`, Connected.json, Connected.done, LiveUI.done, Close.done, Install.done.

Hashes instalados:

- Linux host `d9e93b03fe88c1961922ba8eda40bad318e46dc14a5227e506aac59e436b8497`.
- Windows WPF DLL `6397f62ce9f434ae0a57f25ef2a5671dc043aad16f14918770bd6ba034385578`, puente `f978ca24a399063e79489f56f5b19baf0eadb2336bafc0404d451d5b2bc0fdee`. Renderers conservados.

Queda pendiente probar la pérdida de red con una sesión de video activa, curso de reconexión y las mediciones restantes de T20, junto con la ejecución del fixture completo de cancelación. No se revocó el vínculo real ni se generó una nueva inscripción, por lo que no se reclama una nueva validación integral del flujo de aprobación local. El usuario continúa su uso habitual. Cambios instalados desde working tree; commit/push y sincronización pendientes de autorización.
