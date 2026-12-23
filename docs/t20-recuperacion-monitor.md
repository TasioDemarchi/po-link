# T20 — Recuperación tras cambios del monitor virtual

Fecha: 2026-12-21. Base Git `3eb338feb5661fac691ac53fb98bdd3233b1faad`, sobre los cambios de red/publicación T20 aún sin publicar.

## Incidencia y recuperación real

Usuario informó que no podía reconectar Windows a Omarchy. El host no escuchaba en TCP/UDP debido a una recuperación independiente pendiente, no por cambio de red. El journal mostraba `independent recovery still pending` y el watchdog reintentaba `Original configuration or monitor state changed`. Panel físico activo, salida virtual ausente. El snapshot de H4 tenía tres ventanas originales y cinco archivos. Tres archivos coincidían exactamente; los restantes tenían únicamente:
- `workspaces-merged`: dos registros de workspaces desplazados desde `gliff-1`.
- `scaling`: una entrada de auditoría añadida por la acción de cambio de escala del monitor temporal `gliff-1`, de 1,25 a 1.

Con el bloqueo de transacción exclusivo, se verificó que quitar esas entradas producía exactamente el contenido original. Se respaldaron los archivos modificados y el snapshot en `~/.local/state/po-link-recovery-repair-07kgmh24`, fuera de Git, y se restauraron ambos archivos mediante reemplazo atómico. No se alteraron configuraciones ajenas ni se borró directamente el snapshot. El watchdog completó su recuperación y liberó la concesión a las 21:22:39; host listo 21:22:40, vinculado, TCP 48126/48127 y descubrimiento UDP desde Windows PASS.

## Corrección

`apps/linux-host/src/workspaces.py` normaliza únicamente entradas de Omarchy con formato esperado que pertenecen a la salida virtual ya retirada. Para `workspaces` y `workspaces-merged` exige que los registros restantes sean idénticos al snapshot. Para `scaling` exige que el historial original sea un prefijo intacto y cada línea añadida sea un registro de auditoría completo de esa misma salida virtual. Si existen otros cambios o entradas malformadas, conserva los archivos ajenos y mantiene la recuperación pendiente. Valida todos los archivos antes de escribir y verifica su contenido antes de cada reemplazo atómico. Conserva las comprobaciones de H4 del panel original, workspaces, identidades, foco, cinco archivos, guard y watchdog.

## Validación

- `PYTHONDONTWRITEBYTECODE=1 python3 tests/integration/t16-monitor-state.py` PASS (3 pruebas, incluidos registros virtuales, cambios ajenos/malformados, validación previa a escritura y reintento idempotente). Reproducción de los dos archivos exactos guardados en el respaldo de la incidencia PASS.
- Linux Rust nativo: `cargo fmt --check`, `cargo build --offline --locked`, `cargo clippy --offline --locked --all-targets -- -D warnings`, `cargo test --offline --locked` PASS (8 pruebas del binario y 3 del servicio, fixture de red Windows ignorado por diseño).
- Actualización del binario de usuario con sesión cerrada y respaldo del anterior en `~/.local/state/po-link-t20-recovery-update.NtCFvH`. Identidad cifrada intacta. Host instalado SHA-256 `b1017db7ba1c1ab92fd964190be0f63ea0249f50ed7853270a49621f37d5a240`; Windows conserva la versión T20 anterior.
- El usuario autorizó una sesión real breve. Se preparó respaldo independiente y temporal, se abrió desde el cliente Windows vinculado con TLS por Wi-Fi a escala virtual 1,25 y se ejecutó `omarchy-hyprland-monitor-scaling --monitor gliff-1 1`. Se verificó la entrada de auditoría añadida para el monitor virtual y escala 1. Cierre voluntario normal desde renderer; watchdog terminó automáticamente a las 21:26:05. Verificación posterior: los cinco archivos idénticos byte por byte, modo/DPMS/workspace activo del panel físico idénticos, posiciones de las cinco ventanas supervivientes restauradas, sin snapshot/concesión de recuperación, temporizador de respaldo cancelado, tarea de ensayo Windows retirada y WPF de inicio disponible.
- Evidencia privada Linux: directorio indicado en `/tmp/po-link-t20-recovery-test`, con cinco archivos previos, geometría, ventanas y auditoría durante sesión; evidencia privada Windows `D:\dev\po-link-t20-recovery-evidence\LiveUI.ps1`, Ready.done, LiveUI.done y estadísticas privadas. No se añadieron reglas de firewall.
- La entrada real de escala se ensayó con una sesión gráfica; la regresión del estado de workspaces fusionados se reprodujo con los archivos reales de la incidencia y casos controlados no gráficos. La matriz H4 completa con destrucción de procesos/corte de red y revisión independiente de la nueva limpieza permanecen pendientes para la aceptación integral. Cambios instalados localmente; sin commit/push.
