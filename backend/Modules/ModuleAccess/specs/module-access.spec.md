# Backend de acceso a módulos

El contrato HTTP, las reglas de persistencia y los criterios de aceptación se definen en [la spec compartida](../../../../specs/module-access.spec.md). Las consultas y mutaciones usan EF Core; los secretos se almacenan únicamente como hashes. La autorización administrativa consulta el tipo de usuario vigente en cada petición.

## Consulta de usuarios para módulos

- **Autenticación**: `Authorization: Bearer <API_KEY>` (64 caracteres) y `X-Module-Id: <UUID>`. Valida existencia del módulo y hash SHA-256 de la API key (`401` si faltan, tienen formato inválido o no coinciden) y módulo activo (`403` si está inactivo). Todas las respuestas incluyen `Cache-Control: no-store`.
- **Rutas**:
  - `GET /api/modules/users/{id}` (`200` objeto usuario o `404`; `400` si `id` no es UUID válido).
  - `GET /api/modules/users/by-email?email=...` (`200` objeto usuario o `404`; `400` si `email` falta o está vacío).
  - `GET /api/modules/users/by-enrollment/{enrollment}` (`200` objeto usuario o `404`; `400` si `enrollment` está vacío).
  - `GET /api/modules/users?id=...&email=...&enrollment=...&fullName=...` (`200` `{ "users": [ ... ] }`; `400` si no se envía ningún filtro o `id` no es UUID válido).
- **Consultas y DTOs**: usar LINQ asíncrono sobre `User`, `UserType` y `Student` sin filtrar por `user_modules` (un usuario excluido del módulo también puede consultarse). `fullName` compara `first_names + paternal_last_name + coalesce(maternal_last_name, '')` en minúsculas y sin espacios. Los DTOs devuelven `{ id, firstNames, paternalLastName, maternalLastName, googleEmail, microsoftEmail }` sin `userType` ni identificadores internos de proveedor; incluyen `"student": { "enrollmentNumber", "careerId", "careerName", "semester" }` únicamente cuando el tipo de usuario es `default` y existe registro en `students`, omitiendo `student` en cualquier otro caso.
