# Acceso a módulos externos

Estado: implementado (incluida la revocación central); la verificación con un servicio externo real y la revisión visual están pendientes. Contrato del proyecto derivado LoginControl.

## Alcance

LoginControl es el único inicio de sesión. Las aplicaciones externas reciben un código opaco temporal, lo canjean desde su backend y crean su sesión propia con la identidad devuelta. Cada usuario puede tener varios módulos y cada módulo varios usuarios.

El registro de cada módulo (`entryUrl` / `entry_url`) recibe únicamente la URL base HTTPS del sitio (por ejemplo, `https://serviciosocialtecmonclova.com`, sin path distinto de `/`, sin query, sin fragmento y sin userinfo). No se admite `http://` en ningún entorno, ni siquiera en `localhost` o direcciones loopback. LoginControl resuelve automáticamente la ruta `<sitio>/auth/remote-login` tanto para `launch` (`?ticket=...`) como para `authorize` (`?code=...&state=...`). El módulo externo tiene la obligación de exponer `/auth/remote-login` con HTTPS.

Solo `superadmin`, comprobado contra la base en cada petición, administra módulos y asignaciones/exclusiones. El acceso a módulos sigue un modelo opt-out con restricción `adminOnly`:
- Los módulos activos con `adminOnly = false` son accesibles por defecto para cualquier usuario autenticado, salvo que exista una exclusión explícita (`user_modules.is_active = false`).
- Los módulos activos con `adminOnly = true` son accesibles únicamente para usuarios `admin` y `superadmin`, sujeto igualmente a exclusión en `user_modules`.

## Persistencia

El esquema completo vive en [`database.sql`](../database.sql), incluyendo `modules` (UUID, nombre, URL base HTTPS del sitio, `admin_only`, hash de API key, activo), `user_modules` (PK usuario/módulo, activo para exclusiones/reactivaciones), `revoked_sessions` (`id` UUID del `jti` y `expires_at`), y `auth_tokens` (UUID, usuario, módulo, hash único, creación, vencimiento, `browser_confirmed`, `central_session_id`, `central_session_expires_at` y `used_at`, junto con el índice parcial `auth_tokens_active_session_idx`). Conservar usuarios y tipos actuales. Claves y códigos usan 32 bytes criptográficos; guardar SHA-256 y no el secreto original. Código con vigencia de 60 segundos y un solo uso.

El esquema en `database.sql` y los mapeos EF deben coincidir. No existen archivos de migración separados; editar el SQL o reiniciar contenedores no modifica bases existentes.

## HTTP

Rutas relativas al origen público HTTPS de LoginControl. Respuestas con `Cache-Control: no-store`.

| Método y ruta | Entrada y salida |
| --- | --- |
| `GET /api/modules` | Cookie: lista de módulos activos accesibles `{id,name,entryUrl,isActive,adminOnly}` (en `Development`, incluye `debugWarning` si `entryUrl` no es HTTPS base válido; se omite en `Production`). |
| `POST /api/modules/{id}/launch` | Cookie y origen exacto: `{url}` hacia `<entryUrl>/auth/remote-login` con query `ticket`. Usuario obtenido de sesión, nunca de entrada. |
| `GET /api/modules/authorize` | Cookie, query `{ticket,state}`: confirma navegador, consume ticket y redirige a `<entryUrl>/auth/remote-login` con `{code,state}`. |
| `POST /api/modules/exchange` | Header `Authorization: Bearer API_KEY`, JSON `{moduleId,code}`; devuelve `{user:{id,firstNames,paternalLastName,maternalLastName,googleEmail,microsoftEmail},session:{id,expiresAt}}`. |
| `POST /api/modules/validate-session` | API key del módulo y `{moduleId,userId,sessionId,expiresAt}`; responde `204` únicamente si la sesión, módulo y acceso siguen vigentes (`401` si inválido o revocado). |
| `GET /api/modules/users/{id}` | Headers `Authorization: Bearer <API_KEY>` y `X-Module-Id: <UUID>`: `200` objeto usuario o `404` (`400` si `id` es inválido). |
| `GET /api/modules/users/by-email?email=...` | Headers `Authorization: Bearer <API_KEY>` y `X-Module-Id: <UUID>`: `200` objeto usuario por correo Google o Microsoft (case-insensitive) o `404` (`400` si falta o está vacío). |
| `GET /api/modules/users/by-enrollment/{enrollment}` | Headers `Authorization: Bearer <API_KEY>` y `X-Module-Id: <UUID>`: `200` objeto usuario por matrícula exacta (case-insensitive) o `404` (`400` si está vacía). |
| `GET /api/modules/users?id=...&email=...&enrollment=...&fullName=...` | Headers `Authorization: Bearer <API_KEY>` y `X-Module-Id: <UUID>`: búsqueda por filtros exactos (`AND`, mínimo un filtro); `200` `{ "users": [ ... ] }` (`400` si falta todo filtro o `id` es inválido). |
| `GET /api/admin/modules` | Solo superadmin: catálogo `ModuleView` (`{id,name,entryUrl,isActive,adminOnly}`, y `debugWarning` únicamente en `Development` si `entryUrl` no es HTTPS base válido), sin claves. |
| `POST /api/admin/modules` | `{name,entryUrl,isActive,adminOnly}`; devuelve `{module,apiKey}` una sola vez (`module` incluye `adminOnly`). |
| `PATCH /api/admin/modules/{id}` | `{name,entryUrl,isActive,adminOnly}`; modifica módulo y devuelve `ModuleView`. |
| `POST /api/admin/modules/{id}/key` | Reemplaza clave; devuelve `{apiKey}` una sola vez. La anterior deja de funcionar. |
| `GET /api/admin/users?search=...` | Usuarios existentes con UUID, nombres y correos, sin identidades de proveedor. |
| `GET /api/admin/users/{userId}/modules` | Módulos con `isActive` de acceso efectivo, `adminOnly` y `moduleActive` del catálogo. |
| `PUT /api/admin/users/{userId}/modules/{moduleId}` | `{isActive}`; desactivar crea o actualiza la fila `user_modules` con `is_active = false`; activar reactiva filas desactivadas o mantiene acceso. |
| `GET /api/admin/modules/{moduleId}/users` | Usuarios con estado `isActive` de acceso efectivo. |
| `PUT /api/admin/modules/{moduleId}/users` | `{mode,userIds,isActive}`; desactivar crea o actualiza filas `user_modules` con `is_active = false`; activar reactiva filas desactivadas o mantiene acceso; resultado `{created,changed,unchanged}`. |

Mutaciones con cookie requieren origen exacto configurado; canje y consulta de usuarios autentican módulo, no cookie. No ampliar CORS para peticiones entre backends. Campos de identidad nulables: apellido materno y ambos correos; al menos un correo está registrado. No entregar tipo de usuario, JWT ni identificadores externos de proveedor.

Errores: `400` entrada o código inválidos (incluye usado, vencido o de otro módulo, o falta de filtros/parámetros requeridos en consulta), `401` sesión o API key/módulo inválidos (`Authorization` / `X-Module-Id` ausente o API key no coincide), `403` autorización, origen, módulo inactivo o asignación deshabilitados, `404` recurso administrativo o usuario ausente. Errores de canje no entregan identidad. Fallos transitorios deben controlarse sin exponer excepciones ni secretos.

### Consulta de usuarios para módulos

Los módulos registrados pueden consultar usuarios servidor a servidor mediante los endpoints `GET /api/modules/users...`:

- **Autenticación y alcance**: todas las rutas requieren `Authorization: Bearer <API_KEY>` (64 caracteres) y `X-Module-Id: <UUID>`. Se valida que el módulo exista y la API key coincida (`401` si falta, tiene formato inválido o no coincide) y que el módulo esté activo (`403` si está inactivo). Permite consultar cualquier usuario registrado en LoginControl, esté o no excluido del módulo en `user_modules`. Todas las respuestas incluyen `Cache-Control: no-store`.
- **Rutas y filtros**:
  - `GET /api/modules/users/{id}`: busca por UUID del usuario (`200` objeto usuario, `404` si no existe, `400` si `id` es inválido).
  - `GET /api/modules/users/by-email?email=...`: busca por `google_email` o `microsoft_email` sin distinguir mayúsculas/minúsculas (`200` objeto usuario, `400` si `email` falta o está vacío, `404` si no existe).
  - `GET /api/modules/users/by-enrollment/{enrollment}`: busca por matrícula exacta en `students.enrollment_number` sin distinguir mayúsculas/minúsculas (`200` objeto usuario, `400` si está vacía, `404` si no existe).
  - `GET /api/modules/users?id=...&email=...&enrollment=...&fullName=...`: filtra con `AND` usando al menos un parámetro y responde `200` con `{ "users": [ ... ] }` (`400` si no se envía ningún filtro o si `id` no es un UUID válido). `fullName` compara el nombre completo concatenado (`first_names + paternal_last_name + coalesce(maternal_last_name, '')`) convertido a minúsculas y sin espacios.
- **Payload de usuario**: `{ id, firstNames, paternalLastName, maternalLastName, googleEmail, microsoftEmail }` sin `userType` ni identificadores internos de proveedor (`googleSubject`, `microsoftTenantId`, `microsoftObjectId`). Si el usuario tiene rol `default` y registro en `students`, se incluye `"student": { "enrollmentNumber", "careerId", "careerName", "semester" }` (con `careerId`, `careerName` y `semester` nulables); en caso contrario (`docente`, `admin`, `superadmin` o `default` sin registro en `students`), se omite la propiedad `student`.

## Asignaciones particulares y masivas (exclusiones opt-out)

Administrar desde un usuario o desde un módulo modifica las mismas filas en `user_modules`. Bajo el modelo opt-out, la ausencia de fila en `user_modules` permite acceso si el módulo está activo y cumple `adminOnly` (`false` para cualquier usuario autenticado; `true` únicamente para `admin` y `superadmin`). Las actualizaciones son idempotentes y no borran usuarios.

Lotes usan `mode=selected` con lista explícita no vacía de UUID, o `mode=all` sin selección. Una lista vacía nunca significa todos. Validar todos los IDs antes de escribir y deduplicar selección. Desactivar (`isActive = false`) crea la fila `user_modules` con `is_active = false` si no existía o actualiza la existente a `false`; activar (`isActive = true`) reactiva filas desactivadas existentes o mantiene el acceso cuando no hay exclusión. Contar filas creadas, cambiadas y sin cambios. No modificar filas de otros módulos.

`mode=all` comprende una instantánea de usuarios existentes al ejecutar la operación; altas posteriores conservan el acceso por defecto según su tipo y `adminOnly`. El lote es transaccional, sin resultados parciales, y la PK impide duplicados concurrentes. La interfaz confirma operaciones globales y muestra sus resultados.

## Emisión y canje

La emisión comprueba sesión, existencia del usuario, módulo activo, restricción `adminOnly` y ausencia de exclusión (`user_modules.is_active = false`). El navegador solo recibe `<entryUrl>/auth/remote-login` con `ticket` (y posteriormente con `code` y `state`), sin API key ni identidad. La URL registrada (`entryUrl`) debe ser únicamente la URL base HTTPS del sitio (sin path distinto de `/`, sin query, sin fragmento ni usuario/contraseña).

El canje autentica la API key del módulo, comprueba vigencia, correspondencia, no uso y autorización actual. Consumo y lectura de identidad forman una transacción coherente con las desactivaciones concurrentes. Solo se entrega identidad después de confirmar transacción. Dos canjes simultáneos: exactamente uno obtiene datos. Respuesta perdida después del consumo exige nuevo lanzamiento; no se vuelve a entregar identidad.

Desactivar módulo o asignación bloquea canjes pendientes y la validación de sesiones propias. La revocación central impide canjear códigos vinculados a esa sesión y rechaza sus validaciones posteriores. Cambios de URL y clave requieren nuevo intento.

## Correlación automática del navegador

El usuario aprobó este ajuste antes de la entrega. El flujo consta de 2 pasos de navegador: `launch` emite un ticket preliminar y devuelve `<entryUrl>/auth/remote-login?ticket=...`, no con `code`. `auth_tokens.browser_confirmed` distingue tickets (`false`) de códigos canjeables (`true`); valor por defecto `false`.

Al recibir `ticket` en `/auth/remote-login`, el módulo genera un `state` aleatorio URL-safe de 32 a 128 caracteres, lo guarda en una cookie propia de correlación y redirige el navegador a `GET /api/modules/authorize?ticket=...&state=...`. LoginControl exige sesión válida del mismo usuario del ticket, permisos actuales (módulo activo, `adminOnly` y sin exclusión) y ticket sin usar ni vencer. Consume el ticket y genera código confirmado en una transacción serializable. Devuelve `302` a `<entryUrl>/auth/remote-login?code=...&state=...` con el mismo `state`. No acepta destinos del cliente.

El receptor compara `state` recibido con su cookie y elimina esa correlación antes de canjear. Sin coincidencia no hace canje ni crea sesión. El canje rechaza tickets preliminares. Un ticket de otra persona no se autoriza aunque sea válido. El usuario no ve otro login; sin sesión central, se rechaza para que vuelva a LoginControl.

Validar `state` con caracteres ASCII alfanuméricos, guion y guion bajo; límites 32..128. El receptor usa una cookie HttpOnly, Secure, SameSite=Lax con vigencia breve. No cargar recursos externos en recepción; usar Referrer-Policy: no-referrer en redirecciones y limpiar parámetros al terminar. Estos requisitos forman parte del contrato del receptor, que LoginControl no puede imponer sobre otro dominio.

## Aceptación

- Dashboard lista solo módulos activos accesibles (respetando `adminOnly` y sin exclusión en `user_modules`); llamada directa sin permiso no emite código.
- Solo superadmin vigente administra; cambio de tipo se refleja en la siguiente petición, aunque el JWT conserve otro tipo.
- Código correcto entrega exactamente identidad prevista; inválido, usado, vencido o cruzado no entrega datos.
- Canje concurrente consume una vez; desactivación concurrente tiene orden transaccional definido.
- Clave ausente, incorrecta o reemplazada se rechaza; secretos nunca aparecen en listados.
- Exclusiones y reactivaciones por usuario, módulo y lote son consistentes; repetir no duplica filas.
- Alta posterior a excluir todos conserva acceso por defecto según su tipo y `adminOnly`; IDs desconocidos rechazan lote entero.
- Consulta de usuarios para módulos exige `Authorization: Bearer <API_KEY>` (64 caracteres) y `X-Module-Id: <UUID>` válidos (`401` si falta o no coincide, `403` si módulo inactivo), permite consultar usuarios excluidos del módulo, normaliza `fullName` sin espacios y en minúsculas, omite `userType` e identificadores de proveedor, e incluye `student` únicamente para usuarios `default` con registro en `students`.
- Login, logout y vencimiento institucional conservan su comportamiento.
- Pruebas con PostgreSQL aislado y compilaciones de ambas áreas; build no sustituye comprobaciones funcionales.

Guía transferible: [module-integration.md](../module-integration.md). Plan: [module-access-plan.md](../plans/module-access-plan.md).

## Revocación central

Cada sesión central contiene un identificador aleatorio (`jti` en el JWT). El código confirmado queda asociado a ese identificador y a su vencimiento; el canje lo devuelve al módulo junto con la identidad. Un módulo autenticado con su API key consulta el estado de esa sesión y de su asignación en cada petición protegida (`POST /api/modules/validate-session`). Cerrar sesión (`POST /api/session/logout`) registra la revocación en `revoked_sessions` antes de eliminar la cookie. Ante error de comunicación, sesión revocada o datos inválidos, el módulo deniega acceso.

La consulta de sesión utiliza el índice parcial `auth_tokens_active_session_idx` sobre módulo, usuario, sesión y vencimiento para códigos confirmados y utilizados (`WHERE browser_confirmed AND used_at IS NOT NULL`), incluido directamente en `database.sql`.

No hay limpieza automática. Un código confirmado y canjeado debe conservarse al menos hasta vencer su sesión central, incluso si sus 60 segundos de canje ya terminaron: borrarlo antes deniega las sesiones activas. Una revocación debe conservarse al menos hasta vencer la sesión central. Los tickets preliminares y códigos no canjeados pueden necesitarse hasta su propio vencimiento. Cualquier limpieza futura debe añadir un margen de reloj, comprobar todos los consumidores y probarse con sesiones activas, revocadas y vencidas; sin esas garantías, no eliminar filas. Respaldar y medir el crecimiento antes de programar mantenimiento.
