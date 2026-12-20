# REVIEW — H1

Fecha: 2026-12-20. Revisión técnica independiente de **H1 — Viabilidad técnica**.

- **Veredicto:** `APPROVED`
- **Base Git:** `edce110aade5c2bd731f2c561939f024f7bb7aaf`
- **Objetivo Git:** `61d92d7c70735a603165e8f6c4a4821c26e2b23f`
- **Alcance:** commits `edce110..61d92d7` (H1: T1–T4, actualización autorizada de [SPEC.md](../SPEC.md), [TASKS.md](../TASKS.md), `docs/`, `scripts/` y parches en `docs/experiments/`). El commit `57b5710` (adelanto visual autorizado de H5/T17 en `apps/windows-client/`, `DESIGN.md` y `reference/`) queda fuera del criterio técnico de H1 y no se audita en este informe.

## Hallazgos

### P2 — Medio

1. **[docs/h1-t4-medicion-decision.md:196](h1-t4-medicion-decision.md#L196)** — La variante Windows seleccionada para integración es un artefacto de CI sin firma (`gliff-win` run `50316835121`, artifact `17234364590`, commit `46fed40bce8c18294b7330fc767c084b2d0d33cb`) y no tiene inventario transitivo propio de dependencias/licencias (solo se inspeccionó el `NOTICE` de `v0.6.0`).
   - **Impacto:** los artefactos de GitHub Actions expiran, complicando la reproducibilidad, y pueden existir cambios de dependencias/avisos entre `v0.6.0` y el commit CI.
   - **Corrección:** fijar un release firmado o compilar desde el commit/tag exacto, generar su inventario transitivo (equivalente a [h1-t4-gliff-server-dependencies.txt](h1-t4-gliff-server-dependencies.txt)) y archivar hash/avisos antes de empaquetar (T9/T19).

2. **[docs/h1-t4-medicion-decision.md:94](h1-t4-medicion-decision.md#L94)** — OpenH264 (`openh264` y `openh264-sys2`, BSD-2-Clause) queda vinculado en el árbol Linux normal ([h1-t4-gliff-server-dependencies.txt:67-68](h1-t4-gliff-server-dependencies.txt#L67-L68)) y en Windows aunque el flujo use VA-API/Media Foundation; la cobertura de patentes de H.264/OpenH264 no está resuelta para distribución.
   - **Impacto:** no bloquea el desarrollo privado local en H2–H4, pero sí impide redistribuir binarios de `po-link` sin definir estrategia de códec/licenciamiento.
   - **Corrección:** resolver antes de H5/T19 si se compila sin OpenH264 (si aplica), si se usa el mecanismo oficial de Cisco o si se acota la distribución.

3. **[docs/h1-t4-medicion-decision.md:212](h1-t4-medicion-decision.md#L212)** — El impacto en Enshrouded (<5 %) se midió con el cliente CI zero-copy **antes** del parche de pacing y con series de 90 s (3×30 s), no con el binario final (que entrega ~3,4 % más frames a cap 30 y ~6,0 % más a cap 60) ni con los 180 s por condición usados en la metodología original.
   - **Impacto:** aunque el margen observado (0,79–1,51 %) es amplio, falta confirmar en el binario integrado que no supera el 5 % (especialmente en `1% low`).
   - **Corrección:** repetir la comparativa 3×60 s (minimizado y visible, caps 30/60) con el pacing final y la política de minimización en T15/T20.

4. **[docs/h1-t4-medicion-decision.md:199](h1-t4-medicion-decision.md#L199)** — La instrucción de reproducción omite `--unidiff-zero` para [gliff-v0.5.1-t4-diagnostics.patch](experiments/gliff-v0.5.1-t4-diagnostics.patch) (sí indicado en [h1-t4-optimizacion-gliff.md:9](h1-t4-optimizacion-gliff.md#L9)), y ese parche mezcla el cambio funcional seleccionado (`POLINK_T4_INFLIGHT_4`) con trazas de depuración y la bandera `POLINK_T4_VULKAN=1` que provoca `VK_ERROR_DEVICE_LOST` en Radeon 840M.
   - **Impacto:** menor reproducibilidad literal desde esa sección y riesgo de arrastrar código diagnóstico o una ruta Vulkan inestable al integrar en el servidor propio.
   - **Corrección:** al integrar en H2/H3, extraer solo los cambios funcionales mínimos (piso de frames en vuelo, pacing por fase y `max_fps` configurable, sin `POLINK_T4_VULKAN`) y documentar el flag `--unidiff-zero` si se mantienen los parches históricos.

### P3 — Bajo

5. **[docs/experiments/gliff-v0.5.1-t4-pacing.patch:18](experiments/gliff-v0.5.1-t4-pacing.patch#L18)** — El parche lee `std::env::var(...)` repetidamente en rutas activas (también en `:26` y `:135`).
   - **Impacto:** sobrecarga menor e innecesaria en código productivo (aceptable para POC).
   - **Corrección:** al integrar, resolver la configuración una sola vez al iniciar la sesión.

6. **[scripts/h1-t4-summary.ps1:11](../scripts/h1-t4-summary.ps1#L11)** — La columna `Dropped` usada en [scripts/h1-t4-summary.ps1:55](../scripts/h1-t4-summary.ps1#L55) no forma parte de `$required` y compara `'true'`/`'True'` de forma redundante (PowerShell `-in` es case-insensitive).
   - **Impacto:** si una versión/opción de PresentMon omite `Dropped`, el script reporta `0` frames descartados sin advertir.
   - **Corrección:** incluir `Dropped` en `$required` o emitir advertencia si la columna no existe.

7. **[docs/experiments/gliff-v0.5.1-t4-pacing.patch:13](experiments/gliff-v0.5.1-t4-pacing.patch#L13)** — `git diff --check` falla (código 2) por espacios finales en líneas vacías de contexto (`:13`, `:87`, `:93`, `:166`).
   - **Impacto:** ruido menor en `git diff --check` (común en parches unificados; no rompe `patch`/`git apply`).
   - **Corrección:** no tocar el parche archivado (invalidaría su SHA-256); evitar versionar parches con ruido si se reemplazan.

## Validación

### Ejecutado y verificado localmente

- `git status --short` limpio en `61d92d7c70735a603165e8f6c4a4821c26e2b23f`; escaneo del diff sin secretos ni claves privadas.
- `bash -n scripts/h1-t1-monitor.sh` y `py_compile` en `scripts/h1-t2-restore.py`, `scripts/h1-t4-interaction.py` y `scripts/h1-t4-motion.py`: `SYNTAX_OK`.
- `git diff --check edce110aade5c2bd731f2c561939f024f7bb7aaf..61d92d7c70735a603165e8f6c4a4821c26e2b23f`: código 2 únicamente por las 4 líneas vacías de contexto con espacio en `docs/experiments/gliff-v0.5.1-t4-pacing.patch`.
- Hashes SHA-256 verificados en Linux:
  - `gliff-v0.5.1-t4-diagnostics.patch`: `f8184dba1afd300e13595bc0a69070e71f4959739d9669bb7a2017e6a83a0281` (idéntico byte a byte a `/tmp/po-link-h1-t4-opt-hIriSq/experiment-u0.patch`).
  - `gliff-v0.5.1-t4-latency-instrumentation.patch`: `005afff29f2c44e072805e0356590c0b343c4a0f39ca148c41eade3bb1c6cbbf`.
  - `gliff-v0.5.1-t4-pacing.patch`: `c06b0e72ee858454a1ec9eaa0ed1d5db66cc11f043b479d60d55165fdd2a26f8` (idéntico a `/tmp/po-link-h1-t4-pacing-PnAl2X/pacing-final.patch`).
  - Binario `gliff-server-final`: `379d96bcbc92a134a0789ce661b214bfa54ea55d0479675b8e5b1178567c9cc8`.
  - Binarios experimentales intermedios (`1ee1a60c...`, `b07d8395...`, `ee3a9359...`, `730b620d...`, `8f708d5e...`) coincidentes con los hashes documentados.
- `patch --dry-run` limpio de `gliff-v0.5.1-t4-latency-instrumentation.patch` sobre `session-original.rs` y de `gliff-v0.5.1-t4-pacing.patch` sobre `session-instrumented.rs`.
- Logs locales en `/tmp/po-link-h1-t4-pacing-PnAl2X/`:
  - `final-test.log`: `49 passed; 0 failed` (incluida `phase_pacing_carries_small_delay_and_restarts_after_stall`).
  - `final-60-target.log` y `final-30-target.log`: 25/25 eventos `key ` cada uno.
  - `final-60-server.log` y `final-30-server.log`: sin errores de encode/decode (solo 2 `WARN hypr_capture::thread` `BufferConstraints` esperables durante los resizes de arranque).
- Inventario [h1-t4-gliff-server-dependencies.txt](h1-t4-gliff-server-dependencies.txt): 114 entradas bajo licencias permisivas (sin GPL/AGPL/LGPL).
- Revisión de seguridad/recuperación en [scripts/h1-t1-monitor.sh](../scripts/h1-t1-monitor.sh) y [scripts/h1-t2-restore.py](../scripts/h1-t2-restore.py): validan panel activo antes de eliminar salida virtual, usan temporizador `systemd-run --user` independiente, restauran workspaces por identidad/PID evitando colisiones y solo restauran el archivo de estado `workspaces` si coincide byte a byte con el snapshot original.
- `gliff-server --version` confirmó `0.5.1`.

### Criterios de aceptación H1 verificados

- Sesión original Hyprland existente conservada.
- Resize real en vivo con dimensiones nativas y 4:4:4 (`Dual420`).
- Recuperación verificada de panel, workspaces y hashes, incluida prueba física de tapa con inhibidor temporal.
- Evaluación documental de alternativas (Sunshine/Moonlight y Omarchy-Stream) y decisión de motor (Gliff).
- Conexión vinculada <5 s (1,23–1,33 s).
- Resize programático <1 s (307–328 ms desde `SetWindowPos`).
- Cadencia ~30/60 FPS (`29,997` / `59,892` FPS en confirmación de 82 s).
- Medianas de latencia por software dentro de los umbrales V1 autorizados en `SPEC.md` (`83,94` ms en 30 FPS y `51,12` ms en 60 FPS), con RTT ICMP medido aparte.
- Cribado de impacto en juego <5 % con cliente zero-copy previo al pacing.

### Limitaciones y validaciones no ejecutadas en esta revisión

- Los CSV crudos y logs de Windows (`%TEMP%\po-link-h1-t4*`) residen en la PC gamer y no son accesibles desde Linux; se verifican únicamente su coherencia documental, scripts y hashes registrados.
- `hyprctl version` no pudo conectarse al socket gráfico desde este entorno aislado, y `rustc`/`cargo` no están en el `PATH` de esta sesión (se verificaron los logs persistidos de build/test).
- Pendientes explícitamente delegados a hitos posteriores: gesto manual de resize (T11), medición física entrada→píxel (T10/T20), repetición Enshrouded 180 s con pacing final (T15/T20), estabilidad prolongada a 30/60 FPS exactos (T9/T18) y resolución de distribución H.264/OpenH264 e inventario Windows (T19).

## Siguiente acción

Codex puede dar por aprobado **H1** y avanzar a **H2** (previa autorización para iniciar H2 y registrar su referencia Git inicial en [TASKS.md](../TASKS.md)). Los hallazgos P2/P3 quedan como seguimiento para H2/H3/H5 antes de integrar el servidor parcheado, depender de un binario Windows definitivo o empaquetar para distribución.
