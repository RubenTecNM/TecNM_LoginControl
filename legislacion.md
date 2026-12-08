# Marco legal, protección de datos y licenciamiento

Este documento resume cómo `TecNM_LoginControl` implementa medidas técnicas y documentales alineadas con la normatividad mexicana de protección de datos personales y el licenciamiento de software abierto.

## 1. Licencia de software

Este repositorio se distribuye bajo la **Licencia MIT** (ver [LICENSE](LICENSE)).

- Permite el uso, copia, modificación, fusión, publicación, distribución y sublicenciamiento del software, conservando el aviso de derechos de autor y la nota de licencia.
- El software se proporciona «tal cual», sin garantía expresa o implícita, conforme al texto de [LICENSE](LICENSE).

## 2. Protección de datos personales y fundamento constitucional

El tratamiento de datos dentro de la plataforma se alinea con:

- **Artículo 16, párrafo segundo, de la Constitución Política de los Estados Unidos Mexicanos:** reconoce el derecho a la protección de los datos personales y el ejercicio de los derechos de Acceso, Rectificación, Cancelación y Oposición (**ARCO**).
- **LFPDPPP** (y, en el ámbito público institucional correspondiente al TecNM Campus Monclova, la **LGPDPPSO**): principios de licitud, finalidad, lealtad, consentimiento, proporcionalidad (minimización), responsabilidad y seguridad.

El responsable del tratamiento y de la atención de solicitudes ARCO es el **Instituto Tecnológico Superior de Monclova (TecNM Campus Monclova)**.

El **Aviso de Privacidad Integral** se encuentra disponible públicamente dentro de la propia aplicación web en la ruta `/aviso-de-privacidad` (accesible desde el pie de página y desde la pantalla de inicio de sesión antes de autenticarse).

## 3. Inventario de datos recabados en base de datos

De acuerdo con el esquema definido en [`database.sql`](database.sql), la plataforma aplica minimización de datos y **no recaba datos personales sensibles** ni contraseñas de usuarios:

| Tabla | Campos vinculados a personas | Categoría | Finalidad |
| --- | --- | --- | --- |
| `users` | `first_names`, `paternal_last_name`, `maternal_last_name` | Datos identificativos | Mostrar identidad institucional en el portal y en módulos autorizados. |
| `users` | `google_email`, `microsoft_email` | Contacto institucional | Validar dominio autorizado (`@itsmva.edu.mx` / `@monclova.tecnm.mx`) y asociar la cuenta. |
| `users` | `google_subject`, `microsoft_tenant_id`, `microsoft_object_id` | Identificadores federados OIDC | Evitar suplantación y vincular de forma unívoca la identidad emitida por el proveedor. |
| `users` | `user_type_id` | Perfil institucional | Determinar acceso a módulos administrativos y de catálogo (`user_types`). |
| `user_modules` | `user_id`, `module_id`, `is_active` | Control de acceso | Registrar exclusiones o reactivaciones de acceso a módulos externos. |
| `auth_tokens` | `user_id`, `module_id`, `token_hash`, `created_at`, `expires_at`, `used_at`, `central_session_id` | Trazabilidad de acceso | Emitir tickets y códigos efímeros (60 s, un solo uso) para inicio de sesión en módulos externos. |
| `revoked_sessions` | `id` (`jti`), `expires_at` | Seguridad de sesión | Invalidar sesiones cerradas antes de su vencimiento. |

## 4. Principio de Seguridad y medidas criptográficas implementadas

El cumplimiento técnico del Principio de Seguridad se sustenta directamente en la arquitectura del código fuente:

- **Autenticación federada sin contraseñas locales (`backend/Modules/Session/SessionAuthentication.cs`):** el inicio de sesión se delega mediante **OpenID Connect (OIDC) con PKCE** (`ResponseType = code`, `UsePkce = true`) a Microsoft Entra ID y Google Workspace. La aplicación nunca solicita, transmite ni almacena contraseñas de usuarios finales.
- **Protección criptográfica de secretos (`backend/Modules/ModuleAccess/ModuleAdminService.cs` y `database.sql`):** las claves API de módulos (`modules.api_key_hash`) y los códigos/tickets de intercambio (`auth_tokens.token_hash`) se generan con 32 bytes criptográficos aleatorios y se almacenan exclusivamente como **hash SHA-256** (`bytea` de 32 bytes).
- **Sesión segura y libre de datos personales en el JWT (`backend/Modules/Session/SessionService.cs`):** el JWT emitido dura 1 hora, se firma con una clave simétrica de al menos 256 bits (`Session__SigningKey`), no incluye correos, nombres ni identificadores externos, y viaja únicamente en la cookie técnica `tecnm_session` con banderas `HttpOnly`, `Secure` y `SameSite=Lax`.
- **Cifrado en tránsito y base de datos (`frontend/docker/default.conf`, `compose.yaml`, `README.md`):** comunicación obligatoria mediante **HTTPS (TLS 1.2 / TLS 1.3)** entre cliente, frontend, backend y módulos externos; autenticación de PostgreSQL con `scram-sha-256`; archivos `.env` y llaves TLS excluidos del control de versiones (`.gitignore`).
- **Disponibilidad y monitoreo (`specs/health.spec.md`):** el backend expone los endpoints `/api/health` y `/api/health/database` para verificación operativa continua.
