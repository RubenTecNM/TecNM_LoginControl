<script setup lang="ts">
import { useRouter } from 'vue-router'
import { UiAlert, UiBasePage, UiButton, UiCard, UiLayout, UiPageHeader, UiTable } from '../../../shared/components'

const router = useRouter()

interface DataInventoryRow {
  id: string
  category: string
  fields: string
  purpose: string
}

const dataColumns: { key: keyof DataInventoryRow & string; label: string }[] = [
  { key: 'category', label: 'Categoría' },
  { key: 'fields', label: 'Datos recabados' },
  { key: 'purpose', label: 'Finalidad' },
]

const dataRows: DataInventoryRow[] = [
  {
    id: 'identificacion',
    category: 'Identificativos',
    fields: 'Nombre(s), apellido paterno y apellido materno',
    purpose: 'Identificar al titular en el portal y en los módulos institucionales autorizados.',
  },
  {
    id: 'contacto',
    category: 'Contacto institucional',
    fields: 'Correo electrónico institucional (@monclova.tecnm.mx o @itsmva.edu.mx)',
    purpose: 'Validar pertenencia a la comunidad tecnológica y vincular la cuenta de acceso.',
  },
  {
    id: 'identidad',
    category: 'Identificadores federados',
    fields: 'Identificador estable del proveedor (sub de Google; tid y oid de Microsoft)',
    purpose: 'Garantizar la unicidad de la cuenta y prevenir suplantación de identidad.',
  },
  {
    id: 'acceso',
    category: 'Perfil y trazabilidad',
    fields: 'Tipo de usuario, permisos de módulos y registros temporales de sesión/revocación',
    purpose: 'Administrar el acceso a aplicaciones institucionales y mantener la seguridad de la sesión.',
  },
]
</script>

<template>
  <UiBasePage fluid class="privacy-page">
    <div class="privacy-container">
      <UiPageHeader
        eyebrow="Protección de datos personales"
        title="Aviso de Privacidad Integral"
        description="Tecnológico Nacional de México — Instituto Tecnológico Superior de Monclova (TecNM Campus Monclova)."
      >
        <UiButton variant="secondary" @click="router.push('/')">Volver al inicio</UiButton>
      </UiPageHeader>

      <UiLayout kind="stack">
        <UiCard title="1. Responsable del tratamiento y fundamento legal">
          <div class="privacy-copy">
            <p>
              El <strong>Instituto Tecnológico Superior de Monclova (TecNM Campus Monclova)</strong> es el responsable del tratamiento, resguardo y protección de los datos personales recabados a través de la plataforma <strong>TecNM_LoginControl</strong>.
            </p>
            <p>
              El tratamiento se realiza con fundamento en el <strong>Artículo 16, párrafo segundo, de la Constitución Política de los Estados Unidos Mexicanos</strong>, así como en los principios y deberes previstos en la <strong>Ley Federal de Protección de Datos Personales en Posesión de los Particulares (LFPDPPP)</strong> y, en el ámbito público institucional aplicable, la <strong>Ley General de Protección de Datos Personales en Posesión de Sujetos Obligados (LGPDPPSO)</strong>.
            </p>
          </div>
        </UiCard>

        <UiCard
          title="2. Datos personales recabados"
          description="La plataforma aplica el principio de minimización y únicamente almacena los datos indispensables para el acceso único institucional."
        >
          <UiTable label="Inventario de datos personales recabados" :columns="dataColumns" :rows="dataRows" />
          <UiAlert tone="info" title="Sin datos sensibles ni contraseñas" class="privacy-alert">
            Esta plataforma <strong>no recaba datos personales sensibles</strong> (origen étnico, estado de salud, información genética, creencias religiosas, opiniones políticas ni datos biométricos) y <strong>no solicita ni almacena contraseñas</strong>, ya que la autenticación se delega mediante OpenID Connect (OIDC) con PKCE a los proveedores institucionales autorizados.
          </UiAlert>
        </UiCard>

        <UiCard title="3. Finalidades del tratamiento y transferencias">
          <div class="privacy-copy">
            <p><strong>Finalidades primarias (necesarias para el servicio):</strong></p>
            <ul class="privacy-list">
              <li>Autenticar la identidad de estudiantes, docentes y personal administrativo mediante sus cuentas institucionales.</li>
              <li>Gestionar la sesión única central y controlar el acceso autorizado a los módulos y aplicaciones del campus.</li>
              <li>Prevenir accesos no autorizados, revocar sesiones cerradas y proteger la integridad del servicio.</li>
            </ul>
            <p>
              No se utilizan sus datos para finalidades secundarias, mercadotecnia ni prospección comercial.
            </p>
            <p>
              <strong>Transferencias:</strong> únicamente se intercambian datos mínimos de identificación (UUID interno, nombre y correo institucional) con los módulos externos institucionales expresamente autorizados por el Instituto cuando el titular decide acceder a ellos, así como el flujo técnico de validación con los proveedores de identidad institucionales (Microsoft Entra ID y Google Workspace).
            </p>
          </div>
        </UiCard>

        <UiCard title="4. Derechos ARCO y revocación del consentimiento">
          <div class="privacy-copy">
            <p>
              Como titular de sus datos personales, usted tiene derecho a ejercer en todo momento sus derechos de <strong>Acceso, Rectificación, Cancelación y Oposición (ARCO)</strong>, así como a solicitar la revocación de su consentimiento o la limitación del uso de sus datos.
            </p>
            <p>
              La atención, recepción, trámite y resolución de las solicitudes ARCO es responsabilidad directa del <strong>Instituto Tecnológico Superior de Monclova (TecNM Campus Monclova)</strong>, a través de su Unidad de Transparencia y el área administrativa institucional correspondiente en las instalaciones del campus, acreditando la identidad del titular conforme a los plazos y requisitos establecidos en la legislación vigente.
            </p>
          </div>
        </UiCard>

        <UiCard title="5. Seguridad, uso de cookies y cambios al aviso">
          <div class="privacy-copy">
            <p>
              <strong>Medidas de seguridad:</strong> las comunicaciones se protegen mediante cifrado en tránsito obligatorio (HTTPS / TLS 1.2 y 1.3), las claves de integración y códigos de un solo uso se resguardan exclusivamente mediante hash criptográfico SHA-256, y el acceso a la base de datos utiliza autenticación segura (<code>scram-sha-256</code>).
            </p>
            <p>
              <strong>Uso de cookies:</strong> el sistema utiliza exclusivamente la cookie técnica <code>tecnm_session</code> (con banderas <code>HttpOnly</code>, <code>Secure</code> y <code>SameSite=Lax</code>) para mantener la sesión autenticada durante un máximo de una hora. No contiene datos personales ni se emplean cookies de publicidad o seguimiento.
            </p>
            <p>
              <strong>Actualizaciones:</strong> cualquier modificación al presente Aviso de Privacidad Integral se publicará y estará disponible permanentemente en esta misma sección de la plataforma.
            </p>
          </div>
        </UiCard>
      </UiLayout>
    </div>
  </UiBasePage>
</template>

<style scoped>
.privacy-page {
  min-height: 100%;
}

.privacy-container {
  width: 100%;
  max-width: 1040px;
  margin: 0 auto;
  padding: 32px;
}

.privacy-page :deep(.intro) {
  flex-wrap: wrap;
  align-items: flex-end;
  gap: 16px 24px;
  padding-bottom: 24px;
  border-bottom: 1px solid var(--color-border);
}

.privacy-page :deep(.eyebrow) {
  color: var(--color-accent);
  font-size: 11px;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: .05em;
  margin-bottom: 8px;
}

.privacy-copy {
  display: grid;
  gap: 12px;
}

.privacy-copy p {
  max-width: none;
}

.privacy-list {
  margin: 0;
  padding-left: 20px;
  display: grid;
  gap: 6px;
  color: var(--color-text-secondary);
}

.privacy-alert {
  margin-top: 24px;
  margin-bottom: 0;
}

.privacy-page :deep(td) {
  white-space: normal;
  min-width: 160px;
}

@media (max-width: 800px) {
  .privacy-container {
    padding: 24px 16px 32px;
  }
}
</style>
