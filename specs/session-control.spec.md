# Inicio de sesión institucional

Estado: implementado; las pruebas con proveedores reales requieren configuración y cuentas institucionales. Este contrato corresponde al proyecto derivado `TecNM_LoginControl`.

## Alcance y reglas

Cualquier persona con una cuenta válida de los dominios institucionales permitidos puede iniciar sesión con Google o Microsoft y ver una bienvenida con su nombre y tipo. Cada usuario tiene exactamente un tipo: `superadmin`, `admin`, `docente` o `default`. El tipo `superadmin` permite administrar módulos y asignaciones conforme al [contrato de módulos](module-access.spec.md). Los tipos `admin`, `docente` y `default` no conceden funciones administrativas. El alta automática inicial asigna `default` y clasifica según el formato de matrícula institucional.

No hay autorregistro arbitrario, edición de usuarios o correos ni renovación automática. Una cuenta desconocida se crea automáticamente solo después de validar la identidad, el correo, la organización del proveedor y verificar si corresponde unificarla con un usuario existente por matrícula; recibe tipo `default` antes de aplicar la clasificación automática. Las cuentas ya registradas conservan su tipo (`docente`, `admin`, `superadmin`) y nombres; si conservan tipo `default`, se aplica la misma clasificación automática al iniciar sesión. La integración con aplicaciones y la autorización administrativa se definen en el [contrato de módulos](module-access.spec.md). La corrección de registros y la asignación de tipos distintos de `default` (como `admin` y `superadmin`) son externas al login. La bienvenida de las altas nuevas usa los nombres validados del proveedor; si faltan, usa el correo.

- **Formato de matrícula**: la parte local del correo institucional (antes de `@`, tras recortar espacios y convertir a minúsculas) cumple la expresión `^[a-z]+[0-9]{8}$` (al menos una letra minúscula seguida exactamente de 8 dígitos).
- **Google** requiere correo verificado del dominio exacto `itsmva.edu.mx` y organización Workspace autorizada. Si el correo ya existe sin `sub`, se vincula el `sub` validado; si el correo no existe y no aplica unificación por matrícula, se crea la cuenta con tipo `default` y se guarda el `sub`. Después deben coincidir correo y `sub`.
- **Microsoft** requiere correo del dominio exacto `monclova.tecnm.mx` y tenant autorizado. Si el correo ya existe sin identificadores, se vinculan `tid` y `oid` validados; si el correo no existe y no aplica unificación por matrícula, se crea la cuenta con tipo `default` y se guardan ambos. Después deben coincidir correo y ambos identificadores. El tipo de cuenta y el claim `acct` no determinan el acceso.
- **Unificación entre proveedores por matrícula**: antes de crear un nuevo usuario, si el correo validado cumple el formato de matrícula, se busca si ya existe un usuario con el correo del proveedor contrario para la misma matrícula (`{matricula}@monclova.tecnm.mx` cuando entra por Google, o `{matricula}@itsmva.edu.mx` cuando entra por Microsoft). Si existe y el proveedor entrante está libre (`google_email`/`google_subject` nulos al entrar por Google, o `microsoft_email`/`microsoft_tenant_id`/`microsoft_object_id` nulos al entrar por Microsoft), se vinculan el correo y los identificadores del proveedor entrante a ese mismo usuario. Si el identificador externo ya pertenece a otro usuario o el usuario encontrado por matrícula ya tiene otro correo o identificador vinculado en el proveedor entrante, se rechaza el acceso sin crear ni duplicar cuentas.
- **Clasificación automática de usuarios `default` y tabla `students`**: al iniciar sesión un usuario con tipo `default` (existente o recién creado), si su correo cumple el formato de matrícula, conserva el tipo `default` y se crea automáticamente su registro en la tabla `students` si aún no existe (`user_id` PK y FK a `users.id` con `ON DELETE CASCADE`, `enrollment_number` con la matrícula en minúsculas, `career_id = null`, `semester = null`). Si su correo no cumple el formato de matrícula, su tipo se actualiza automáticamente de `default` a `docente` sin crear registro en `students`.
- No se aceptan subdominios. El dominio no sustituye las comprobaciones de identidad y organización.
- Una identidad ya vinculada no se sustituye durante el inicio de sesión. Si el identificador estable ya pertenece a otro usuario, o el correo ya está vinculado a otro identificador, se rechaza el acceso sin crear ni duplicar cuentas. La vinculación inicial, la unificación por matrícula y el alta automática son atómicas y solo usan claims verificados del proveedor.
- El alta automática usa `given_name` y `family_name`; si faltan, deriva el nombre de `name` y, como último recurso, del correo. Los nombres se normalizan, se recortan a los límites de la tabla y nunca quedan vacíos.
- Para correos se eliminan espacios exteriores y se comparan sin distinguir mayúsculas, también para unicidad por proveedor. Los identificadores externos se comparan exactamente, sin normalización de correo.

## Contrato HTTP

Todas las rutas pertenecen al backend. El frontend usa la misma dirección pública mediante el proxy `/api` cuando esté disponible. Las URL de despliegue y callbacks se configuran por entorno.

| Método y ruta | Acceso | Comportamiento |
| --- | --- | --- |
| `GET /api/session/login/{provider}` | Público | Inicia OIDC para `google` o `microsoft` y redirige al proveedor. Otro valor responde `404`. |
| `GET /api/session/callback/{provider}` | Público, correlacionado | Procesa el callback del proveedor, emite la cookie solo si se autoriza y redirige a la aplicación. Los fallos vuelven a la pantalla de inicio con un resultado genérico, sin tokens ni datos personales en la URL. |
| `GET /api/session` | Cookie de sesión | `200` con los datos actuales del usuario; `401` si la sesión no es válida, fue revocada o el usuario ya no existe. |
| `GET /api/session/careers` | Cookie de sesión | `200` con el catálogo de carreras `[{ id, name }]` ordenado por `name`; `401` si la sesión no es válida, fue revocada o el usuario ya no existe. |
| `POST /api/session/logout` | Cookie de sesión y protección CSRF mediante origen exacto | Registra la revocación (`jti`) en `revoked_sessions` antes de borrar la cookie y responde `204`. No cierra la sesión del proveedor. |
| `PUT /api/session/student` | Cookie de sesión y protección CSRF mediante origen exacto | Recibe `{ careerId, semester }`, valida que `careerId` exista en `careers` y `semester` sea un entero `1` a `14`, y actualiza el registro existente en `students` del usuario autenticado sin modificar `enrollment_number`. Responde `200` con `{ enrollmentNumber, careerId, careerName, semester }`, `400` si los datos son inválidos, `401` si la sesión no es válida, `403` si el origen no coincide y `404` si el usuario no tiene registro en `students`. |

Respuesta de sesión `200`, JSON:

```json
{
  "user": {
    "id": "11111111-1111-4111-8111-111111111111",
    "firstNames": "Ana",
    "paternalLastName": "García",
    "maternalLastName": null,
    "userType": { "code": "default", "name": "Predeterminado" },
    "student": {
      "enrollmentNumber": "i21050357",
      "careerId": null,
      "careerName": null,
      "semester": null
    }
  },
  "expiresAt": "2026-10-29T19:00:00Z"
}
```

`maternalLastName` puede ser `null` o cadena vacía. `student` contiene `{ enrollmentNumber, careerId, careerName, semester }` cuando el usuario cuenta con registro en `students` y es `null` en caso contrario. Mientras un usuario con registro en `students` tenga `careerId` o `semester` en `null`, el portal abre automáticamente un modal flotante (`UiDialog`) sobre el contenido para completar o corregir los campos faltantes; el usuario puede cerrarlo para continuar usando los módulos y reabrirlo desde un aviso persistente hasta completar sus datos. `expiresAt` es la fecha UTC correspondiente al `exp` del JWT. Las respuestas de sesión y errores de autenticación no deben almacenarse en caché. Fallos no revelan si existe una cuenta ni exponen excepciones. Con credenciales de proveedor ausentes, vacías o con espacios, el login responde `503` y el health público sigue disponible. Los errores de configuración o disponibilidad del proveedor se distinguen de un rechazo de identidad en el servidor, sin mostrar detalles sensibles al usuario.

El backend emite un JWT propio con `sub` igual al UUID interno, `iss`, `aud`, `iat`, `exp`, `jti` aleatorio y `user_type` con el código estable. Dura una hora desde su emisión; firma, emisor, audiencia y vencimiento se validan en cada consulta protegida. No contiene correos, nombres, identificadores externos ni secretos. No se introduce en URLs ni es accesible a JavaScript: se transporta en cookie `HttpOnly` y `Secure`. La cookie usa `SameSite=Lax`. El cierre de sesión exige un encabezado `Origin` que coincida con el origen HTTPS del frontend; un origen ausente o diferente responde `403`. Para acceso entre orígenes se permiten credenciales únicamente desde los orígenes CORS configurados.

Si el tipo cambia durante la sesión, el JWT conserva el anterior hasta vencer; la consulta de sesión obtiene el tipo vigente de la base. La administración de módulos verifica el tipo vigente y las asignaciones en la base de datos. La eliminación de un usuario se detecta en la siguiente consulta; no hay heartbeat. Al vencer, se exige iniciar sesión de nuevo, aunque el proveedor puede reconocer una sesión propia existente.

## Criterios de aceptación

1. Cada proveedor permite el ingreso de una cuenta válida. Si el correo no existía y no aplica unificación por matrícula, la cuenta se crea inicialmente con tipo `default`: si cumple formato de matrícula (`^[a-z]+[0-9]{8}$`), conserva `default` y se crea su registro en `students` (`career_id = null`, `semester = null`); si no lo cumple, se reclasifica automáticamente a `docente`. La bienvenida muestra el nombre obtenido del proveedor y el tipo vigente.
2. Si una cuenta nueva o existente tiene formato de matrícula y ya existe un usuario con la misma matrícula en el proveedor contrario cuyo proveedor entrante está libre, ambos proveedores quedan vinculados al mismo usuario; si existe conflicto de correo o identificador en el proveedor entrante, se rechaza el acceso sin duplicar cuentas.
3. Identidad inválida, vencida, no correlacionada, con correo de otro dominio o subdominio, o que no coincide con una identidad ya vinculada no produce una cookie de sesión ni crea cuentas. Se rechazan dominios distintos; una cuenta Microsoft invitada puede acceder si cumple las mismas validaciones y su correo pertenece al dominio permitido.
4. El JWT contiene solo los claims previstos y vence a la hora; uno alterado, vencido o con emisor o audiencia incorrectos se rechaza.
5. La consulta devuelve `401` para una cookie inválida o un usuario eliminado. El frontend consulta al cargar y al regresar a la pestaña, sin polling, y muestra el vencimiento al cumplirse la hora.
6. Cerrar sesión borra la cookie y regresa al inicio; no afecta al proveedor. Una copia previa del JWT se rechaza en la siguiente consulta.
7. Un cambio de tipo aparece en la siguiente consulta, aunque el JWT conserve el valor anterior. La administración de módulos exige `superadmin` vigente; los permisos no se obtienen del tipo anterior incluido en el JWT.
8. Se verifican los flujos con proveedores simulados y base aislada, incluidas el alta automática con clasificación (`default` + `students` vs. `docente`), la unificación entre proveedores por matrícula, la conservación de tipos superiores existentes, las restricciones de `students` y los intentos concurrentes; las pruebas reales dependen de cuentas, configuración y credenciales institucionales.
9. Si el usuario autenticado tiene registro en `students` con `careerId` o `semester` en `null`, `GET /api/session` incluye `user.student`, el portal abre automáticamente un modal flotante (`UiDialog`) cerrable encima del contenido (con aviso para reabrirlo si se cierra sin guardar), consulta el catálogo mediante `GET /api/session/careers` y `PUT /api/session/student` valida que `careerId` exista en `careers`, semestre `1` a `14`, sesión vigente y origen CSRF, persistiendo los datos para que el modal deje de mostrarse una vez completos.

Detalles de implementación y aceptación: [backend](../backend/Modules/Session/specs/session.spec.md) y [frontend](../frontend/src/modules/session/specs/session.spec.md). Referencia de decisiones: [plan](../plans/session-control-plan.md).
