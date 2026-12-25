# Revisión independiente H7

Base `6d6e0b8d23717d7a5ebfec35e374fbd3a5350bae`. Objetivo inicial: working tree H7 completo, incluidos archivos nuevos. Dictamen independiente `CHANGES_REQUIRED` (2026-12-25).

## Hallazgos iniciales

- P1. `ClipboardSync.cs`: si H6 toma primero la compuerta después de una copia de archivos Windows, puede consultar al host sin enviar contenido y reemplazar la selección local con el texto Linux antes de que H7 ofrezca el archivo. Incumple la precedencia Windows de la ronda. El revisor indicó coordinar ambos canales por secuencia y cubrir ese orden.
- P1. `FileClipboardProtocol.cs`: el serializador por defecto de .NET escapaba nombres Unicode. El revisor reprodujo un manifiesto de 74.466 bytes con 100 nombres válidos de 243 bytes UTF-8, superior a 65.536 bytes. Incumple límites admitidos.
- P2. `FileClipboardSync.cs`: una tarea de recuperación de parciales fallida al iniciar quedaba almacenada y todas las reconexiones esperaban la misma excepción, incluso después de liberar el archivo.

Validación independiente inicial: build/fmt/Clippy, 28 pruebas unitarias y 3 de proceso Linux, fixture de widget y diff check PASS. En Windows, comprobador Release cuyo hash coincide con la evidencia, `--file-clipboard-check`, `--clipboard-check` y `--t18-preferences` PASS. Se revisó la evidencia de transferencias, versiones mixtas y rendimiento. Bloqueo Windows diferido por autorización explícita, instalación final pendiente (T28).

## Correcciones de primera revisión

Los tres hallazgos fueron confirmados en el código. La coordinación ahora registra la referencia y secuencia de archivos procesada, preserva la selección local pendiente cuando H6 llega primero y retiene como máximo una actualización H6 que se descarta si el archivo gana o se libera si la operación se abandona y la selección local sigue siendo la misma. Una reconexión de H6 establece su referencia nueva. El comprobador fuerza H6 antes de la ronda de archivos, la respuesta tardía tras el envío, cancelación con actualización válida y descarte al haber una selección más reciente.

Las ofertas validan sus nombres portables antes de emitir JSON con UTF-8 directo. Los nombres admitidos excluyen delimitadores JSON, barras invertidas y controles, y los tamaños se formatean de manera invariante. El comprobador serializa y lee 100 nombres con 120 letras `é` y 100 nombres con 63 caracteres suplementarios (255 bytes UTF-8 por nombre con prefijo), sin alterar caracteres y dentro del frame de 65.536 bytes. Para la recuperación Windows se consume una vez la tarea inicial aunque falle y cada nuevo intento ejecuta la limpieza efectiva antes de abrir canal. Se comprobó un parcial con handle exclusivo, fallo de limpieza y éxito tras liberarlo.

Windows Release WPF y comprobador sin advertencias ni errores, `--file-clipboard-check`, `--clipboard-check` y `--t18-preferences` PASS en worktree nativo Windows. DLL WPF SHA-256 `BE2C92895DEBA74D971987AED0E1D12B55BC74AA722ACB636F1EDFBE4ADCCB6B`, DLL comprobador `DA7AF95671CEE87A2384CDD836274261206FA48A5970C58B4F78A64BF06E83BD`. Linux no cambió en este ciclo. El objetivo es el working tree corregido sobre la misma base. Pendiente nueva revisión independiente y smoke de la versión aprobada en T28. Sin commit/push ni instalación de H7.

## Segunda revisión independiente

Veredicto `CHANGES_REQUIRED`. Los hallazgos del manifiesto Unicode y la recuperación quedaron corregidos, y la prioridad de archivos locales Windows cuando H6 consulta primero quedó protegida. P1 pendiente en el orden inverso: H7 podía tomar la compuerta antes de H6, consultar una oferta Linux y publicar un archivo pequeño sobre texto o PNG recién copiado en Windows antes de que H6 lo enviase. Se confirmó contra la ruta `FileClipboardSync` de consulta/publicación y el temporizador H6. El revisor indicó coordinar secuencias también en esta dirección y forzar H7 primero con un archivo Linux vacío. Validaciones Linux y Windows de la segunda revisión PASS, excepción de bloqueo real Windows mantenida.

## Corrección de segunda revisión

La compuerta compartida conserva ahora la referencia y la secuencia procesada de ambos canales. H7, si gana la compuerta antes de que una copia ordinaria nueva de Windows tenga su ronda H6, difiere su `poll` y libera la compuerta; espera brevemente y vuelve a comprobar. H6 establece la referencia al iniciar su canal bajo la misma compuerta y registra la secuencia después del intercambio (incluida una selección aplicada). La aceptación y publicación H7 continúan comprobando la selección y el permiso. La regresión usa texto y PNG sintéticos, fuerza la adquisición H7 primero frente a un manifiesto Linux de archivo vacío, verifica que se difiere la consulta y que Windows conserva la copia ordinaria; realiza la transmisión H6 de los bytes mediante el codec productivo y verifica su recepción íntegra antes de permitir la consulta H7. Se conservan las regresiones de la dirección inversa de la primera revisión.

Compilación/publicación Windows Release y comprobador nativo sin advertencias/errores, `--file-clipboard-check`, `--clipboard-check`, `--t18-preferences` PASS. Cliente WPF SHA-256 `521813FD80EF4762596C2D67AD5E23F2B9D3D5EFC9BABC1AC61506D174D57F6E`, comprobador `615009E9E28BEE1BD1EAB5693994AF55D88CB59DF10115CE94D11954FFC702F3`. Linux permanece sin cambios desde la primera revisión. Objetivo final: working tree corregido sobre la base inicial. Pendiente tercer dictamen; segundo ciclo automático de correcciones agotado, conforme a AGENTS.md.

## Tercera revisión independiente

**APPROVED**. El revisor verificó la última corrección de precedencia inversa: H7 libera la compuerta antes de consultar archivos si H6 tiene texto o PNG Windows pendiente, y H6 registra la secuencia tras el intercambio. Ejecutó la regresión de ambos formatos y revisó los hallazgos anteriores, todos resueltos. No identificó defectos accionables. Build/fmt/Clippy, 28 unitarias y 3 de proceso Linux, comprobador de widget y diff check PASS; dos comprobaciones específicas de entorno omitidas durante esta revisión. Windows nativo H7/H6/preferencias PASS, hashes de cliente Release y fixture coincidentes con la corrección. Evidencia de pegado real y rendimiento revisada; bloqueo Windows diferido por autorización explícita. Se autoriza avanzar a publicación, sincronización, instalación y smoke de binarios finales, conservando vínculo y preferencias. H7 permanece pendiente del cierre de T28 hasta verificar los manifiestos y smoke instalados.
