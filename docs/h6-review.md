# Revisión independiente de H6 — Portapapeles compartido

**Veredicto: CHANGES_REQUIRED.** Los dos hallazgos P1 bloquean el cierre de H6.

| Alcance | Referencia Git |
| --- | --- |
| Base de H6 | `3eb338feb5661fac691ac53fb98bdd3233b1faad` |
| Objetivo revisado (T21–T23) | `c0e4fd47397c3bb7aad6cdd0c79d327145d3aeff` |

## P1 — La marca de privacidad y los bytes pueden pertenecer a selecciones distintas

En `apps/linux-host/src/clipboard.rs`, líneas 83–118 del objetivo, un proceso de `wl-paste` lista los tipos MIME y otro obtiene los bytes. Si el usuario cambia una selección pública por una sensible del mismo tipo entre ambas operaciones, el host puede enviar el contenido sensible con la decisión de privacidad anterior.

**Corrección y aceptación.** Vincular la inspección y la lectura a la misma oferta Wayland. Descartar la captura si pierde esa referencia. Cubrir con una prueba determinista el reemplazo de una selección pública por otra sensible durante la captura. El receptor debe conservar su portapapeles y la siguiente copia pública debe sincronizarse normalmente.

## P1 — Una lectura inicial fallida puede transmitir contenido previo

En `apps/linux-host/src/clipboard.rs`, líneas 88–89, 129–134 y 160–166 del objetivo, un fallo de `wl-paste`, incluido un timeout, puede producir `Ok(None)`. El host acepta ese resultado como referencia inicial y confirma que está listo. Si la siguiente lectura devuelve el contenido preexistente, se transmite como si el usuario acabara de copiarlo.

**Corrección y aceptación.** Distinguir un fallo de lectura de una selección vacía y establecer una referencia fiable antes de confirmar la sesión. Simular un timeout inicial seguido de una lectura exitosa del mismo contenido preexistente. El receptor debe conservar su portapapeles hasta que se produzca una copia nueva.

## Evidencia y estado

La revisión identificó ambos casos por inspección de código. En el objetivo revisado, `cargo test --offline --locked` pasó 12 pruebas unitarias y 3 de proceso. El fixture que requiere Windows nativo quedó omitido. La evidencia nativa de T23 cubre transferencia, historial, pausa, bloqueo y reconexión. Quedó pendiente validar los dos escenarios anteriores. [Informe nativo de H6](h6-portapapeles.md)

H6 queda pendiente de corrección, validación y nueva revisión independiente.
