# Acceso a módulos

La bienvenida muestra los módulos activos asignados en una cuadrícula responsiva de tarjetas (`UiCard`), con filtro local por nombre o dominio, estado mediante `UiBadge`, dominio limpio del sitio, aviso de desarrollo si la URL no cumple HTTPS y botón de acceso que abre la URL emitida por el servidor.

Cuando el usuario es `superadmin`, la interfaz separa mediante `UiChip` la vista de «Mis módulos» de «Administración», donde gestiona el catálogo en `UiTable`, el registro o edición con `UiField` y `UiToggle`, la rotación de claves y las asignaciones por usuario o módulo. Las claves se muestran únicamente al crearlas o reemplazarlas. Las operaciones masivas distinguen seleccionados de todos los usuarios existentes y requieren confirmación para todos. La interfaz informa errores, evita envíos simultáneos, conserva soporte claro/oscuro, accesibilidad y diseño responsive desde 375 px; el backend verifica sesión y autorización.
