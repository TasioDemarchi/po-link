# Correcciones de revisión H5 — Vinculación por aprobación local

Fecha: 2026-12-21. Informe independiente [h5-review.md](h5-review.md): **CHANGES_REQUIRED**, P1 y P2. Base de la corrección `8b0570315a68b5edd47c17b2745d21add4f50b7e` (objetivo revisado). Base H5 de la ampliación `3a48f73b806c5ae78dde18b319ce60eb1d7a052c`. Objetivo de segunda revisión: working tree Omarchy `/home/tachi/dev/po-link`. Windows clon principal limpio en la base revisada; checkout nativo aislado `D:\dev\po-link-h5-review-test` en la misma base con los archivos de la corrección. Autorización expresa del usuario para corregir y probar ambos hallazgos, sin commit/push ni avance a T20.

## P1 — Cancelación persistente y reconciliación

**Confirmado.** La versión revisada guardaba anticipadamente el token DPAPI. Cuando Linux ya había persistido el vínculo, un fallo durante `pair_cancel` o `revoke` podía conservar el candidato como vínculo ordinario. Reproducción nativa antes de modificar el cliente: el host Rust de ensayo confirmó `pair_poll`, retuvo la respuesta TLS; el cliente WPF ejecutó Cancelar y se perdió `pair_cancel`. Al recrear el modelo WPF con AutoConnect habilitado, el objetivo revisado autenticó el token. Resultado esperado de reproducción: fallo de regresión Windows, código 82, `REPRO P1: cancelled candidate authenticated on restart with AutoConnect enabled`. El fixture Linux confirmó `authenticate -> authenticated` después de la cancelación. Se revocó ese token de ensayo tras la reproducción.

Corrección en `LinkCredentialStore`, `SecureControl`, `PreviewViewModel` y ventana principal. `CancellationPending` se persiste atómicamente dentro del mismo registro DPAPI antes de cancelar el poll (también al cerrar la ventana durante la espera). Si no puede guardarse la intención, el cliente informa el fallo y permite reintentar la cancelación. Un enlace pendiente solo habilita reconciliación: `pair_cancel`; si ya se comprometió el mismo token, `revoke` con identidad TLS fijada. Se retira el registro al confirmar cancelación, revocación o rechazo autenticado de ese token durante revocación. Los errores de transporte conservan intención y credencial, incluso al salir del proceso. El cliente reintenta al iniciar, periódicamente en inicio y mediante botón de reintento, incluyendo IP manual o rediscovery con pin existente. Se bloquean autenticación, reconexión, apertura de canales y nuevas solicitudes de pareja con el token marcado; `PoLink.VideoBridge` reutiliza la misma protección. Una cancelación explícita tras un resultado incierto también conserva la intención. Se conserva la recuperación ordinaria de una respuesta final perdida sin cancelación y la compatibilidad con el JSON DPAPI H2 de tres campos.

### Regresión conjunta reproducible

`apps/linux-host/src/security/windows_race_fixture.rs` es un fixture Rust de pruebas nativas marcado `#[cfg(test)]`/`#[ignore]`, excluido del host distribuido. Utiliza un estado cifrado privado nuevo, TLS 1.3 real del host, la implementación productiva de `poll_approval`, `cancel_approval`, `revoke` y `authenticate`, y escucha LAN explícita. Simula el consentimiento local en el fixture (sin una notificación real), retiene la respuesta final después de que el hash ya fue persistido y deja caer las comunicaciones conforme al modo. Sin motor, monitor virtual ni inhibición de tapa. Los tests Windows ejercitan el mismo ViewModel WPF en dispatcher STA y la DPAPI real, sin configurar motor para el fixture.

Resultados nativos:

| Caso | Resultado |
|---|---|
| Base revisada, final comprometido, respuesta retenida, caída de `pair_cancel` | Fallo reproducido: el candidato cancelado se autentica al reiniciar con AutoConnect |
| DropCancel, cliente corregido | PASS: reinicio del ViewModel y proceso Windows separado mientras falla la limpieza, intención DPAPI retenida, acceso ordinario bloqueado, recuperación revoca exactamente el token y autenticación posterior rechazada |
| DropRevoke, cliente corregido | PASS: host responde `already_linked`, caída de `revoke`, mismos invariantes tras reinicio con AutoConnect y revocación final |
| LostReply sin cancelación | PASS: identidad y token recuperados mediante autenticación normal, revocación de ensayo posterior |
| Cancelación explícita después de error incierto de respuesta final | PASS: guardado de intención, reinicio aislado y revocación confirmada |
| Repetición de cancelación durante poll tras el ajuste anterior | PASS |
| H2 DPAPI anterior sin campo `CancellationPending` y roundtrip DPAPI con campo nuevo | PASS |

Reproducción: iniciar fixture desde `apps/linux-host` en Omarchy con `PO_LINK_RACE_DIRECTORY` apuntando a directorio privado nuevo (0700), `PO_LINK_RACE_LAN=192.168.68.59/22`, `PO_LINK_RACE_MODE=DropCancel|DropRevoke|LostReply`, y `cargo test --offline --locked windows_cancellation_race_fixture -- --ignored --nocapture`. Exclusivamente con servicio real detenido, puerto LAN de ensayo autorizado y sin vínculo existente del usuario. Transferir `enrollment.json` por stdin SSH de identidad estricta al instalador Windows `-Action EnrollHost`, retirar el archivo de ensayo inmediatamente. Windows (SDK 10.0.405):

```powershell
dotnet run --project tests/integration/t7-windows/T7.WindowsChecks.csproj --no-build -- --approval-cancel-race 192.168.68.59 cancel
dotnet run --project tests/integration/t7-windows/T7.WindowsChecks.csproj --no-build -- --approval-cancel-offline
```

Crear `recover` dentro del directorio del fixture y, en nuevo proceso Windows:

```powershell
dotnet run --project tests/integration/t7-windows/T7.WindowsChecks.csproj --no-build -- --approval-cancel-recover
```

Para LostReply usar `keep` en el primer comando y omitir offline/recover. Para cancelar después del error incierto usar `late` en DropCancel. Crear `stop` al terminar. Cada escenario usa una identidad aislada y revoca/elimina su credencial de prueba. El cliente original y sus archivos se reservan/restauran previamente; no ejecutar sobre un vínculo de uso real. La fixture no modifica el estado de instalación de po-link.

Registros Linux privados, sin tokens en logs: `/tmp/po-link-h5-race-base-xSUyMA/fixture.log`, `/tmp/po-link-h5-final-DropCancel-00dfYj/fixture.log`, `/tmp/po-link-h5-final-DropRevoke-6hgFN7/fixture.log`, `/tmp/po-link-h5-final-LostReply-rqUENG/fixture.log`, `/tmp/po-link-h5-explicit-late-nUYD1N/fixture.log`, `/tmp/po-link-h5-explicit-cancel-qCZSWC/fixture.log`. Registros Windows `D:\dev\po-link-h5-review-evidence\baseline.log`, `final-DropCancel-{prepare,offline,recover}.log`, `final-DropRevoke-{prepare,offline,recover}.log`, `final-LostReply-prepare.log`, `explicit-{late,cancel}-{prepare,recover}.log`. En los dos modos de falla, logs del fixture confirman que durante la nueva ejecución de Windows no aparecen solicitudes authenticate/video de ese candidato, y tras recuperar la red aparecen `pair_cancel -> erroralready_linked`, `revoke -> revoked` y `authenticate -> errorunauthorized` (esta última es la comprobación deliberada del token revocado). La adquisición original/recuperación directa del token se comprueba con pin TLS real.

## P2 — Caducidad durante consulta de bloqueo

**Confirmado.** Se instrumentó únicamente la llamada a consulta de escritorio como callback en la misma función `poll_approval`, con producción pasando `crate::power::desktop_unlocked`. La nueva prueba `approval_expiring_during_lock_check_cannot_commit` establece aprobación a punto de expirar, verifica que la consulta empieza vigente y fuerza que termine pasada la caducidad. Antes de corregir la condición, la prueba Rust falló (código 101) con `left={"type":"paired","version":1}`, `right={"code":"pairing_denied","type":"error","version":1}`. Se agregó la segunda verificación temporal inmediatamente después de la consulta y antes de `change_digest`. La prueba final verifica rechazo, retiro de solicitud, estado persistente sin digest y respuesta `unauthorized` de autenticación. También verifica escritorio bloqueado (rechazo) y aprobación vigente/desbloqueada (persistencia y autenticación exitosas). PASS.

## Validación adicional de compatibilidad

- Omarchy nativo Linux 7.3.6-17, Hyprland 0.57.2, Rust/Cargo 1.100.1: build/fmt/Clippy/test offline/locked PASS, 9/9 pruebas normales (6 unitarias y 3 de proceso), fixture ignorado por defecto y ejecutado explícitamente para la matriz. Sin modificaciones productivas de protocolo de video ni recuperación H3/H4.
- Windows nativo 26H2 build 26300 SDK 10.0.405: builds WPF/puente/comprobador 0 advertencias/errores; `dotnet test --no-build` WPF código 0 (sin suite WPF), preferencias T18 PASS 12 combinaciones/8 JSON inválidos y ciclo de vida renderer 4 PASS. Regresión legacy storage PASS.
- Host Linux de producción actualizado en unidad transitoria `po-link-h5-review-real.service`, estado privado `/tmp/po-link-h5-review-real-JRPSLi`, sin motor ni inhibición. `--review-recover` de H2 comprobó respuesta manual de vinculación perdida, recuperación por autenticación, pin incorrecto rechazado, token desconocido rechazado y revocación real. `--approval-negative` de H5 PASS los cinco casos de inscripción/pin/token/poll. Escritura del registro original H2 sin indicador también probada.
- Ventana Windows WPF nativa en checkout de prueba contra host real: `tests/integration/approval-windows.ps1 -Phase Cancel|CloseCancel -Directory ... -ClientExe <PoLink.Windows.exe de prueba>`, UI Automation interactiva. Cancel PASS, competencia de token/solicitud pendiente PASS, cierre de ventana durante solicitud y reinicio PASS, host no vinculado, credencial eliminada. `D:\dev\po-link-h5-review-evidence\UI.done`, `Cancel.log`, `CloseCancel.log`. Las solicitudes de prueba fueron coordinadas con el usuario y canceladas automáticamente. No se iniciaron sesiones de streaming ni se hicieron cambios gráficos/energéticos disruptivos, reservados para la validación integral posterior. Se mantienen los ensayos H3/H4 aprobados; no se afirma repetir toda su matriz.
- Binario nativo final host SHA-256 `b9d5a01dcfb9e4454ecd84c7cca2e2ac5693dc03429d55cb69520223bc879aa0`; WPF Debug DLL `165AF7B9C7273E5EAB0954A12AA6206AE31BE41996943F11BBF0E09C0226AA70`; puente Debug DLL `9D70B807740CEDB336EF6A21C99143526664626CD9BCB60933CD4B71929FE785`; comprobador Debug DLL `3CD8BC2A3EA0A75B5FE330CE70EAFBC48B700FC6C3BC1712E226668ED96B9802`. Los motores no se cambiaron ni se lanzaron.
- Restauración final: archivos originales Windows `enrollment.v1` y `preferences.v1.json` restituidos byte por byte (SHA-256 coincidente), `link.v1` ausente como al comenzar, sin proceso de prueba ni tarea programada. Host de prueba y host instalado detenidos, puerto LAN libre, notificaciones retiradas, monitor eDP-1 2880×1800 escala 2 e inhibidores originales. La instalación de uso cotidiano no se reemplazó durante la revisión; las versiones corregidas se validaron de forma aislada. Las reglas LAN previamente autorizadas no se modificaron.

## Estado

Ambos hallazgos confirmados, reproducidos y corregidos con regresiones satisfactorias. Pendiente segundo dictamen independiente **APPROVED**. Solicitud de revisión sobre el working tree Omarchy desde el objetivo revisado `8b0570315a68b5edd47c17b2745d21add4f50b7e`, con la evidencia nativa Windows en el checkout y carpeta indicados. T20 permanece pendiente. Sin commit ni push.
