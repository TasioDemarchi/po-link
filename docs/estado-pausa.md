# po-link V1 — Estado al pausar el desarrollo

Fecha: 2026-12-21. El usuario decidió pausar el proyecto después de aprobar visualmente la interfaz final de T20. La aplicación queda disponible para su uso personal. Al retomar, comenzar por este documento, [AGENTS.md](../AGENTS.md), [SPEC.md](../SPEC.md), [TASKS.md](../TASKS.md) y [DESIGN.md](../DESIGN.md).

## Punto de partida

- Rama `main`, última referencia de código `7a9da10c8defc24e11e9ae28e7a37f3c8525fc61`. Incluye plugin Omarchy, identidad visual del renderer y ajustes por dispositivo aprobados por el usuario. Los clones estaban sincronizados y limpios en esta referencia al preparar la pausa. Este documento y el registro de pausa de TASKS se agregan como documentación posterior.
- Clon Omarchy: `/home/tachi/dev/po-link`. Clon Windows: `D:\dev\po-link`. Repositorio privado existente. Sincronizar únicamente con `git pull --ff-only` tras comprobar rama, HEAD y estado limpio en ambos equipos.
- H1–H4 completados y aprobados por revisiones independientes. H5 tiene T17, T18 y T19 completadas. La ampliación de vinculación por autorización local y las correcciones P1/P2 están aprobadas en [h5-review-final.md](h5-review-final.md).
- H5 sigue abierto por T20. El usuario se ocupa de la validación por uso cotidiano y decidirá cuándo retomar. No iniciar otro hito automáticamente. Las observaciones que reporte se registrarán antes de decidir correcciones y cierre.
- V1 conserva un vínculo activo y una sesión remota. Las futuras conexiones bidireccionales, Windows como host, Omarchy como cliente y múltiples sesiones corresponden a V1.1, según SPEC. Requieren una nueva definición de alcance y autorización.

## Entorno operativo y uso

En Windows, abrir po-link desde Inicio. Seleccionar Conectar para iniciar la sesión autorizada. La tuerca de la tarjeta permite configurar nombre y 30/60 FPS por identidad TLS, consultar el vínculo y revocarlo mediante confirmación. Configuración general contiene conexión automática y overlay. El escritorio virtual utiliza 125 % de escala inicial y ajuste de resolución nativa en resize. El nombre y el icono aparecen en la ventana del renderer. La instalación conserva el vínculo DPAPI y la preferencia local JSON versión 2.

En Omarchy, el icono po-link de la barra superior y el launcher del mismo nombre abren el panel gráfico del plugin `po-link.host`. Allí se puede consultar el estado del servicio/vínculo, iniciar o detener el host y revocar el vínculo con confirmación. Para vincular Windows, aprobar la notificación local en Omarchy. El TLS fijado y la inscripción protegida siguen el flujo aprobado en H5.

En la comprobación de pausa, el host estaba habilitado y activo y había una sesión interactiva en marcha con monitor virtual `gliff-1` a escala 1,25 y watchdog `po-link-recovery.service` activo. Se dejó la sesión y la instalación en su estado de uso. No reiniciar o reinstalar un extremo durante una sesión activa sin coordinar el cierre y preparar la recuperación independiente.

## Versiones instaladas comprobadas al pausar

| Equipo / componente | SHA-256 |
|---|---|
| Omarchy po-link-host | `b9d5a01dcfb9e4454ecd84c7cca2e2ac5693dc03429d55cb69520223bc879aa0` |
| Omarchy gliff-server | `21fb1deb0c1b61e19bc0caa2441b2d671ba103290ea5bce4c275ad4f1b28a3a6` |
| Windows PoLink.Windows.dll | `549b78273049314e1a95d76ddecec238aa20b833d48ec023c9c9dd5b19969889` |
| Windows PoLink.VideoBridge.dll | `ae4740f98dd1f10aac8876911581a6ce43eea04c3e1337d5ba0fad5603104b17` |
| Windows gliff-windows.exe | `30beb805bd71da40b6263e00999b42bb72e37709df24ce39618e69a31e24376c` |

El host y el motor Linux proceden del objetivo de correcciones de autenticación `c5cbfb9989218dc47b71d66ed7eb5dfe5385b8bf`. El plugin y los binarios Windows incorporan los ajustes de T20 validados y posteriormente publicados en `7a9da10`. La instalación Windows se construyó desde el checkout aislado `D:\dev\po-link-t20-name-test`, con el renderer de `D:\dev\po-link-t20-name-build`. Los marcadores de instalación pueden conservar la referencia base del checkout que existía cuando se compilaron los cambios. Los hashes anteriores identifican los binarios efectivamente instalados.

## Cómo retomar

1. Confirmar con el usuario el resultado de uso cotidiano, las incidencias concretas y el alcance de la próxima intervención. Revisar la aceptación pendiente de T20 en TASKS y SPEC.
2. Comprobar estado Git y versiones nativas en ambos equipos, así como el estado de sesión, servicio, watchdog y monitores. El acceso de desarrollo entre equipos está documentado en [ssh-desarrollo.md](ssh-desarrollo.md), con huellas fijadas y verificación estricta. Conservar claves y credenciales fuera de Git. Coordinar acceso físico o comandos privilegiados si son necesarios.
3. Para reconstruir, seguir el orden de parches y versiones fijadas de [apps/video-engine/README.md](../apps/video-engine/README.md), incluidos el parche de identidad de T20 y la variable `PO_LINK_APP_ICON` para Windows. Los procedimientos de instalación y retiro por usuario están en [h5-t19-instalacion.md](h5-t19-instalacion.md) y los README de [Windows](../apps/windows-client/README.md) y [Linux](../apps/linux-host/README.md). Usar herramientas nativas, ejecutar compilaciones y regresiones pertinentes antes de actualizar. Conservar la identidad Linux y los datos DPAPI/preferencias de Windows.
4. Los puertos de operación LAN siguen siendo TCP 48126/48127 y UDP 48126. En la pausa se verificaron las escuchas del host en la LAN; no se cambiaron reglas UFW ni se comprobó su inventario privilegiado. Antes de ensayos de red, verificar localmente las excepciones de los equipos autorizados y coordinar el retiro de reglas temporales cuando ya no sean necesarias. La prueba física WAN desconectada permanece pendiente.
5. Si se requieren pruebas disruptivas, seguir la recuperación de [H4/T16](h4-t16-recuperacion.md). Para una actualización, cerrar la sesión normalmente con autorización del usuario, comprobar restauración del panel físico y workspaces, watchdog finalizado y conservar respaldo de la aplicación anterior. Solicitar autorización antes de commit/push, sincronizaciones y avanzar a otro hito conforme a AGENTS.

## Pendientes de aceptación T20

Se conserva el listado detallado de preparación de T20 en TASKS. La aprobación visual y las regresiones previas acreditan sus alcances específicos. Para cerrar H5, registrar el resultado del uso cotidiano y las mediciones todavía pendientes según SPEC: Ethernet/Wi-Fi y LAN sin WAN, conexión vinculada, resize/Snap/DPI, 30/60 FPS sostenidos a resolución máxima, nitidez y 4:4:4, continuidad/reconexión/recuperación, latencia total de interacción y su distribución estadística, RTT separado, impacto sobre el juego, rendimiento visible/minimizado, y arranque/reinstalación cuando corresponda. Conservar explícitamente cualquier limitación o evidencia insuficiente. La validación integral no se ha dado por completada.

## Evidencia disponible

- Revisiones aprobadas y evidencias históricas en TASKS, [informe T17](h5-t17-interfaz-final.md), [T18](h5-t18-configuracion.md), [T19](h5-t19-instalacion.md) y [correcciones de seguridad H5](h5-review-fixes.md).
- Ajustes T20 documentados cronológicamente en TASKS. Plugin validado en Omarchy y fixture `tests/integration/omarchy-plugin-control.sh`. Windows compilaciones nativas, regresiones de preferencias por identidad y ciclo de vida, pruebas Cargo del renderer e igualdad del icono, migración real y navegación por UI Automation PASS.
- Registros privados Windows en `D:\dev\po-link-t20-window-evidence`, `D:\dev\po-link-t20-device-evidence` y `D:\dev\po-link-t20-gear-evidence`, incluido `LiveUI.ps1`, resultados PASS, instalación previa respaldada y comprobaciones de hashes. Log Cargo en `D:\dev\po-link-t20-name-build\build.log`. Capturas privadas del plugin referenciadas en TASKS. Los archivos privados y temporales no están en Git y su disponibilidad futura debe verificarse.
