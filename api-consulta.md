# API de consulta de usuarios para módulos externos

Especificación práctica para consultar usuarios registrados en LoginControl desde el backend de un módulo externo. Los identificadores, claves, correos, matrículas y nombres de los ejemplos son ficticios.

URL base de ejemplo: `https://logintecmonclova.com` (usar la URL real asignada al entorno de pruebas o producción).

## 1. Requisitos y autenticación

Todas las peticiones deben cumplir lo siguiente:

- **Solo servidor a servidor**: enviar desde el backend del módulo hacia el backend de LoginControl por HTTPS. Nunca llamar desde el navegador ni exponer la API key en código cliente.
- **Headers obligatorios** en cada petición:
  - `Authorization: Bearer <API_KEY>`: API key hexadecimal de 64 caracteres asignada al módulo.
  - `X-Module-Id: <MODULE_UUID>`: UUID del módulo registrado en LoginControl.
- **Módulo activo**: el módulo debe existir y tener `isActive = true`.
- **Alcance**: permite consultar **cualquier usuario registrado** en LoginControl, esté o no excluido del módulo.
- **Caché**: todas las respuestas incluyen `Cache-Control: no-store`.

## 2. Endpoints disponibles

### `GET /api/modules/users/{id}`

Consulta un usuario por su UUID exacto.

- **`200 OK`**: objeto usuario.
- **`400 Bad Request`**: `id` no es un UUID válido o es vacío.
- **`404 Not Found`**: usuario no encontrado.

### `GET /api/modules/users/by-email?email=<correo>`

Consulta un usuario por su correo institucional de Google (`@itsmva.edu.mx`) o Microsoft (`@monclova.tecnm.mx`), sin distinguir mayúsculas/minúsculas.

- **`200 OK`**: objeto usuario.
- **`400 Bad Request`**: parámetro `email` ausente o vacío.
- **`404 Not Found`**: usuario no encontrado.

### `GET /api/modules/users/by-enrollment/{enrollment}`

Consulta un usuario por su matrícula exacta (ej. `i21050357`), sin distinguir mayúsculas/minúsculas.

- **`200 OK`**: objeto usuario.
- **`400 Bad Request`**: matrícula vacía.
- **`404 Not Found`**: alumno/usuario no encontrado.

### `GET /api/modules/users`

Búsqueda por uno o más filtros exactos en query string. Los filtros enviados se combinan con `AND` y es obligatorio enviar al menos uno:

| Parámetro | Descripción |
| --- | --- |
| `id` | UUID exacto del usuario. |
| `email` | Correo exacto de Google o Microsoft (sin distinguir mayúsculas/minúsculas). |
| `enrollment` | Matrícula exacta (sin distinguir mayúsculas/minúsculas). |
| `fullName` | Nombre completo exacto concatenado (`firstNames + paternalLastName + maternalLastName`), en minúsculas y sin espacios. El servidor normaliza espacios y mayúsculas (ej. `anagarcialopez`). |

- **`200 OK`**: `{ "users": [ ... ] }` (devuelve `"users": []` si no hay coincidencias).
- **`400 Bad Request`**: no se envió ningún filtro o `id` no es un UUID válido.

## 3. Formato del payload

La respuesta **nunca** incluye `userType`, `googleSubject`, `microsoftTenantId`, `microsoftObjectId` ni tokens.

### Docente, admin, superadmin o `default` sin registro de alumno

Solo incluye los datos del usuario; la propiedad `student` se omite:

```json
{
  "id": "11111111-1111-4111-8111-111111111111",
  "firstNames": "María",
  "paternalLastName": "Pérez",
  "maternalLastName": "López",
  "googleEmail": "maria.perez@itsmva.edu.mx",
  "microsoftEmail": "maria.perez@monclova.tecnm.mx"
}
```

### Alumno (`default` con registro en `students`)

Incluye los datos del usuario más el objeto `student` (`careerId`, `careerName` y `semester` pueden ser `null` si el alumno aún no los registra):

```json
{
  "id": "22222222-2222-4222-8222-222222222222",
  "firstNames": "Ana",
  "paternalLastName": "García",
  "maternalLastName": null,
  "googleEmail": "i21050357@itsmva.edu.mx",
  "microsoftEmail": "i21050357@monclova.tecnm.mx",
  "student": {
    "enrollmentNumber": "i21050357",
    "careerId": null,
    "careerName": null,
    "semester": null
  }
}
```

### Respuesta de búsqueda (`GET /api/modules/users?...`)

```json
{
  "users": [
    {
      "id": "22222222-2222-4222-8222-222222222222",
      "firstNames": "Ana",
      "paternalLastName": "García",
      "maternalLastName": null,
      "googleEmail": "i21050357@itsmva.edu.mx",
      "microsoftEmail": "i21050357@monclova.tecnm.mx",
      "student": {
        "enrollmentNumber": "i21050357",
        "careerId": null,
        "careerName": null,
        "semester": null
      }
    }
  ]
}
```

## 4. Tabla de campos del payload

| Campo | Tipo | Nulabilidad | Notas |
| --- | --- | --- | --- |
| `id` | String (UUID) | No nulo | Identificador único del usuario en LoginControl. |
| `firstNames` | String | No nulo | Nombre o nombres registrados. |
| `paternalLastName` | String | No nulo | Apellido paterno registrado. |
| `maternalLastName` | String \| `null` | Nullable | Apellido materno; puede ser `null`. |
| `googleEmail` | String \| `null` | Nullable | Correo institucional `@itsmva.edu.mx`; el usuario puede tener uno o ambos correos. |
| `microsoftEmail` | String \| `null` | Nullable | Correo institucional `@monclova.tecnm.mx`; el usuario puede tener uno o ambos correos. |
| `student` | Object | Opcional (omitido) | Solo presente si el usuario es `default` y tiene registro en `students`; en otro caso la propiedad se omite. |
| `student.enrollmentNumber` | String | No nulo (si existe `student`) | Matrícula del alumno. |
| `student.careerId` | String (UUID) \| `null` | Nullable | UUID de la carrera del alumno en el catálogo `careers`; `null` si aún no la registra. |
| `student.careerName` | String \| `null` | Nullable | Nombre de la carrera del alumno; `null` si aún no la registra. |
| `student.semester` | Integer \| `null` | Nullable | Semestre del alumno; `null` si aún no lo registra. |

## 5. Códigos HTTP de respuesta

| Código | Significado |
| --- | --- |
| `200 OK` | Consulta exitosa. |
| `400 Bad Request` | Parámetros faltantes o inválidos (ej. sin filtros en `/api/modules/users`, UUID mal formado, `email` o matrícula vacíos). |
| `401 Unauthorized` | Header `Authorization` o `X-Module-Id` ausente/inválido, o API key incorrecta. |
| `403 Forbidden` | Módulo desactivado (`isActive = false`). |
| `404 Not Found` | Usuario o alumno no encontrado en endpoints de consulta individual. |

## 6. Ejemplos con `curl`

En todos los ejemplos, sustituir `https://logintecmonclova.com`, `API_KEY_DEL_MODULO` y `33333333-3333-4333-8333-333333333333` por los valores reales del entorno y del módulo.

### Consultar por UUID

```bash
curl --request GET 'https://logintecmonclova.com/api/modules/users/22222222-2222-4222-8222-222222222222' \
  --header 'Authorization: Bearer API_KEY_DEL_MODULO' \
  --header 'X-Module-Id: 33333333-3333-4333-8333-333333333333' \
  --header 'Accept: application/json'
```

### Consultar por correo institucional

```bash
curl --request GET 'https://logintecmonclova.com/api/modules/users/by-email?email=maria.perez%40itsmva.edu.mx' \
  --header 'Authorization: Bearer API_KEY_DEL_MODULO' \
  --header 'X-Module-Id: 33333333-3333-4333-8333-333333333333' \
  --header 'Accept: application/json'
```

### Consultar por matrícula

```bash
curl --request GET 'https://logintecmonclova.com/api/modules/users/by-enrollment/i21050357' \
  --header 'Authorization: Bearer API_KEY_DEL_MODULO' \
  --header 'X-Module-Id: 33333333-3333-4333-8333-333333333333' \
  --header 'Accept: application/json'
```

### Buscar por un filtro (`fullName`)

```bash
curl --request GET 'https://logintecmonclova.com/api/modules/users?fullName=anagarcialopez' \
  --header 'Authorization: Bearer API_KEY_DEL_MODULO' \
  --header 'X-Module-Id: 33333333-3333-4333-8333-333333333333' \
  --header 'Accept: application/json'
```

### Buscar combinando filtros (`AND`)

```bash
curl --request GET 'https://logintecmonclova.com/api/modules/users?enrollment=i21050357&email=i21050357%40monclova.tecnm.mx' \
  --header 'Authorization: Bearer API_KEY_DEL_MODULO' \
  --header 'X-Module-Id: 33333333-3333-4333-8333-333333333333' \
  --header 'Accept: application/json'
```

```bash
curl --request GET 'https://logintecmonclova.com/api/modules/users?id=22222222-2222-4222-8222-222222222222&fullName=anagarcia' \
  --header 'Authorization: Bearer API_KEY_DEL_MODULO' \
  --header 'X-Module-Id: 33333333-3333-4333-8333-333333333333' \
  --header 'Accept: application/json'
```
