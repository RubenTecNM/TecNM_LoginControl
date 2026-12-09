# Inicio de sesión y bienvenida

Estado: implementado; la prueba con proveedores reales está pendiente de configuración institucional. Ver [contrato compartido](../../../../../specs/session-control.spec.md).

## Flujo

- La página inicial ofrece iniciar sesión con Google o Microsoft. Cada acción inicia el flujo en el backend; el frontend no recibe tokens del proveedor ni el JWT en una URL.
- Presentar el acceso sin sesión con una introducción institucional y una tarjeta de proveedores inspiradas en el diseño institucional. No mostrar campos de correo ni contraseña. Incluir enlace público al Aviso de Privacidad Integral (`/aviso-de-privacidad`), accesible también desde el pie de página del layout.
- Tras autenticarse, consultar `GET /api/session` y mostrar el portal autenticado a ancho completo con `UiBasePage` y `UiPageHeader`, mostrando el nombre del usuario, la etiqueta del tipo actual mediante `UiBadge`, el botón de cierre de sesión y el panel de módulos disponibles (`ModulesPanel`). Solo `superadmin` accede a los controles administrativos de módulos conforme a [acceso a módulos](../../modules/specs/modules.spec.md).
- Cuando la sesión incluya `user.student` y falte `careerId` o `semester` (`null`), abrir automáticamente un modal flotante (`UiDialog`) sobre el contenido (`StudentRegistrationDialog`) con la matrícula de solo lectura, un selector cargado desde `GET /api/session/careers` (`{ id, name }`) enlazado a `careerId` y un selector de semestre (`1` a `14`), precargando el campo que ya tenga valor. El modal puede cerrarse (botón o `Escape`) sin bloquear el acceso a los módulos, dejando un aviso visible (`UiAlert` con acción para reabrirlo) mientras siga incompleto. Al guardar mediante `PUT /api/session/student`, bloquear envíos duplicados, actualizar el estado de sesión local y cerrar/ocultar el flujo cuando ambos campos queden completos; si uno vuelve a ser `null` en base de datos, el modal vuelve a abrirse al consultar la sesión.
- Consultar al cargar la página y al regresar a la pestaña; no ejecutar heartbeat. Con el vencimiento recibido, actualizar la interfaz cuando se cumpla la hora y solicitar iniciar sesión de nuevo. Al reabrir o volver a la pestaña se consulta el estado real al backend.
- Si la consulta responde `401`, mostrar inicio de sesión; si hay un error de red o del servidor, informar en español y permitir reintentar sin afirmar que el usuario no existe. Un fallo de autenticación muestra un mensaje genérico.
- Ofrecer cierre de sesión mediante `POST /api/session/logout`, con protección CSRF conforme al contrato backend. Al completarse, regresar al inicio. Evitar envíos duplicados y mostrar el estado de la operación.
- Usar componentes compartidos y `UiBasePage`, textos en español de México, navegación por teclado, foco visible, temas claro y oscuro y diseño responsive desde 375 px.

## Aceptación

Los dos proveedores pueden iniciarse y el resultado exitoso muestra nombres y tipo de la base; los rechazos no revelan si el usuario existe. La interfaz consulta al cargar y al volver a la pestaña, maneja `401`, errores de red y vencimiento sin heartbeat. El cierre regresa al inicio sin afectar el proveedor. Verificar teclado, foco, ambos temas, responsive y los comandos de build y layout indicados en las reglas frontend.
