# H6 — Portapapeles compartido

Ampliación solicitada el 2026-12-23. Base Git `3eb338feb5661fac691ac53fb98bdd3233b1faad`, con cambios T20 locales previos. El portapapeles funciona con el host de usuario de Omarchy y el cliente de Windows en segundo plano, incluso sin abrir escritorio remoto. Reutiliza el vínculo TLS existente y no depende de Gliff, monitores virtuales ni inhibidores adicionales.

## Plan

1. T21 (Linux): contrato de transporte autenticado en 48127, adaptador Wayland para texto UTF-8 y PNG, habilitación local explícita, límites y prevención de ecos. Pruebas de framing, validación, autenticación, revocación y pausa.
2. T22 (Windows): adaptador Win32/WPF en el escritorio interactivo, detectar cambios por secuencia, permitir entradas en el historial local (`Win+V`) si está habilitado, excluir contenidos marcados sensibles y deshabilitar roaming de los datos recibidos. Integrar preferencia por vínculo, bandeja con abrir/pausar/salir y arranque en segundo plano al iniciar sesión si el usuario activa la opción. Reconectar por identidad fijada, independientemente del renderer.
3. T23 (Ambos): integración del control en el widget Omarchy, instalación, prueba de ida/vuelta con texto multilínea Unicode e imagen PNG, historial del sistema, arranque, pausa, bloqueo, revocación, pérdida de red y funcionamiento con/sin sesión remota. Comprobar que no hay eco ni interferencia apreciable en el streaming. Documentar evidencia de ambos binarios y solicitar revisión independiente de la ampliación de seguridad.

## Decisiones y aceptación

- Activación explícita en cada equipo, deshabilitada por defecto, sin nuevos puertos ni secretos. Cerrar/pausar el componente, bloquear el escritorio o revocar el vínculo suspende la transferencia. El contenido marcado privado/sensible se omite; la opción de pausa queda disponible para contenidos sin esa marca.
- Solo selección CLIPBOARD estándar (no PRIMARY), texto plano UTF-8 e imágenes PNG sin pérdidas. Límite 16 MiB por ítem, imágenes de hasta 40 millones de píxeles. Archivos, HTML, formatos propietarios y sincronización del historial previo quedan fuera de alcance.
- Al iniciar o reconectar cada extremo toma su portapapeles actual como referencia y espera cambios nuevos. En cambios concurrentes durante una ronda prevalece Windows; no se compara el reloj de los equipos. Tras aplicar un ítem remoto se registra como referencia local para evitar recircularlo. Se sincroniza el último valor observado, no una cola de historial.
- Los datos viajan únicamente en el canal TLS autenticado, en memoria, sin contenido en logs ni almacenamiento propio. Windows y el gestor de portapapeles configurado en Omarchy podrán registrar las copias recibidas según sus propias políticas. Confirmar en vivo el historial Windows, que tiene límites de formatos y tamaño propios.
- Conexión de portapapeles independiente del video; máximo una por vínculo. Una versión anterior rechaza la negociación de la característica y continúa operando normalmente.

Referencia Windows para la implementación: [Win32 clipboard sequence](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getclipboardsequencenumber), [Clipboard formats](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats), [Clipboard history options](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.datatransfer.clipboardcontentoptions.isallowedinhistory).
