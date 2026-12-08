<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import axios from 'axios'
import { modulesApi } from './api/modules'
import {
  UiAlert,
  UiBadge,
  UiButton,
  UiCard,
  UiChip,
  UiDialog,
  UiField,
  UiLayout,
  UiTable,
  UiToggle,
} from '../../shared/components'
import type { Module, User } from './api/types'

const props = defineProps<{ admin: boolean }>()
const emit = defineEmits<{ invalidSession: [] }>()

const activeTab = ref<'modules' | 'admin'>('modules')
const moduleQuery = ref('')
const modules = ref<Module[]>([])
const catalog = ref<Module[]>([])
const users = ref<User[]>([])
const assignments = ref<Module[]>([])
const moduleUsers = ref<User[]>([])
const busy = ref(false)
const error = ref('')
const notice = ref('')
const key = ref('')
const search = ref('')
const moduleUserFilter = ref('')
const selectedUser = ref('')
const selectedModule = ref('')
const selected = ref<string[]>([])
const confirmation = ref(false)
const pending = ref<() => void>(() => {})

const emptyForm = () => ({ id: '', name: '', entryUrl: '', isActive: true, adminOnly: false })
const form = ref(emptyForm())

const catalogColumns: { key: keyof Module & string; label: string }[] = [
  { key: 'name', label: 'Módulo' },
  { key: 'entryUrl', label: 'Sitio' },
  { key: 'isActive', label: 'Estado' },
  { key: 'adminOnly', label: 'Acceso' },
  { key: 'id', label: 'Acciones' },
]

function formatHost(entryUrl: string): string {
  try {
    return new URL(entryUrl).host
  } catch {
    return entryUrl
  }
}

function initials(label: string): string {
  const words = label.trim().split(/\s+/).filter(Boolean)
  if (!words.length) return 'M'
  if (words.length === 1) return words[0].slice(0, 2).toUpperCase()
  return (words[0][0] + words[1][0]).toUpperCase()
}

const filteredModules = computed(() => {
  const query = moduleQuery.value.trim().toLowerCase()
  if (!query) return modules.value
  return modules.value.filter(
    (m) => m.name.toLowerCase().includes(query) || formatHost(m.entryUrl).toLowerCase().includes(query),
  )
})

const userOptions = computed(() => [
  { value: '', label: 'Selecciona un usuario' },
  ...users.value.map((u) => ({ value: u.id, label: `${name(u)} — ${u.googleEmail || u.microsoftEmail || ''}` })),
])

const moduleOptions = computed(() => [
  { value: '', label: 'Selecciona un módulo' },
  ...catalog.value.map((m) => ({ value: m.id, label: m.name })),
])

const filteredModuleUsers = computed(() => {
  const query = moduleUserFilter.value.trim().toLowerCase()
  if (!query) return moduleUsers.value
  return moduleUsers.value.filter((u) =>
    `${name(u)} ${u.googleEmail || ''} ${u.microsoftEmail || ''}`.toLowerCase().includes(query),
  )
})

function confirmAction(action: () => void) {
  pending.value = action
  confirmation.value = true
}

function fail(cause: unknown) {
  if (axios.isAxiosError(cause) && cause.response?.status === 401) emit('invalidSession')
  else error.value = axios.isAxiosError(cause) && cause.response?.status === 403
    ? 'Ya no tienes permiso para administrar módulos.'
    : 'No fue posible completar la operación. Inténtalo nuevamente.'
}

async function run(action: () => Promise<void>) {
  if (busy.value) return
  busy.value = true
  error.value = ''
  notice.value = ''
  try {
    await action()
  } catch (e) {
    fail(e)
  } finally {
    busy.value = false
  }
}

async function load() {
  modules.value = await modulesApi.list()
  if (props.admin) catalog.value = await modulesApi.catalog()
}

function launch(id: string) {
  void run(async () => {
    const data = await modulesApi.launch(id)
    window.location.assign(data.url)
  })
}

function edit(m: Module) {
  form.value = { id: m.id, name: m.name, entryUrl: m.entryUrl, isActive: m.isActive, adminOnly: Boolean(m.adminOnly) }
  key.value = ''
}

function save() {
  key.value = ''
  void run(async () => {
    const { id, ...body } = form.value
    if (id) await modulesApi.update(id, body)
    else {
      const data = await modulesApi.create(body)
      key.value = data.apiKey
    }
    form.value = emptyForm()
    await load()
    notice.value = 'Módulo guardado.'
  })
}

function rotate(id: string) {
  confirmAction(() => {
    key.value = ''
    void run(async () => {
      key.value = (await modulesApi.rotate(id)).apiKey
    })
  })
}

function findUsers() {
  void run(async () => {
    users.value = await modulesApi.users(search.value)
  })
}

function onSelectUser(value: string) {
  selectedUser.value = value
  assignments.value = []
  if (!value) return
  void run(async () => {
    assignments.value = await modulesApi.userModules(value)
  })
}

function toggleAssignment(m: Module) {
  void run(async () => {
    await modulesApi.setUserModule(selectedUser.value, m.id, !m.isActive)
    assignments.value = await modulesApi.userModules(selectedUser.value)
  })
}

async function refreshModuleUsers() {
  moduleUsers.value = await modulesApi.moduleUsers(selectedModule.value)
}

function onSelectModule(value: string) {
  selectedModule.value = value
  selected.value = []
  moduleUsers.value = []
  moduleUserFilter.value = ''
  if (!value) return
  void run(refreshModuleUsers)
}

function bulk(mode: 'selected' | 'all', isActive: boolean, confirmed = false) {
  if (mode === 'selected' && !selected.value.length) return
  if (mode === 'all' && !confirmed) {
    confirmAction(() => bulk(mode, isActive, true))
    return
  }
  void run(async () => {
    const data = await modulesApi.setModuleUsers(
      selectedModule.value,
      mode,
      mode === 'selected' ? selected.value : [],
      isActive,
    )
    notice.value = `Creadas: ${data.created}; cambiadas: ${data.changed}; sin cambios: ${data.unchanged}.`
    selected.value = []
    await refreshModuleUsers()
  })
}

function name(u: User) {
  return [u.firstNames, u.paternalLastName, u.maternalLastName].filter(Boolean).join(' ')
}

onMounted(() => void run(load))
</script>

<template>
  <div class="modules-panel">
    <UiAlert v-if="error" tone="danger" role="alert">{{ error }}</UiAlert>
    <UiAlert v-if="notice" tone="info">{{ notice }}</UiAlert>

    <div v-if="admin" class="modules-tabs" role="tablist" aria-label="Vistas del portal">
      <UiChip :pressed="activeTab === 'modules'" @click="activeTab = 'modules'">
        Mis módulos ({{ modules.length }})
      </UiChip>
      <UiChip :pressed="activeTab === 'admin'" @click="activeTab = 'admin'">
        Administración ({{ catalog.length }})
      </UiChip>
    </div>

    <section v-if="!admin || activeTab === 'modules'" class="modules-section" aria-labelledby="modules-heading">
      <div class="modules-toolbar">
        <div class="modules-toolbar__title">
          <h2 id="modules-heading">Mis módulos</h2>
          <UiBadge tone="info">
            {{ filteredModules.length }} {{ filteredModules.length === 1 ? 'disponible' : 'disponibles' }}
          </UiBadge>
        </div>
        <div v-if="modules.length" class="modules-toolbar__search">
          <UiField
            v-model="moduleQuery"
            label="Buscar módulo"
            type="search"
            placeholder="Filtrar por nombre o dominio…"
          />
        </div>
      </div>

      <UiCard v-if="!modules.length" class="modules-empty">
        <p>No tienes módulos disponibles por el momento.</p>
      </UiCard>

      <UiCard v-else-if="!filteredModules.length" class="modules-empty">
        <p>No se encontraron módulos que coincidan con «{{ moduleQuery }}».</p>
      </UiCard>

      <div v-else class="modules-grid">
        <UiCard
          v-for="m in filteredModules"
          :key="m.id"
          class="module-card"
          :class="{ 'module-card--admin': m.adminOnly, 'module-card--warning': Boolean(m.debugWarning) }"
        >
          <div class="module-card__top">
            <span class="module-card__monogram" :class="{ 'module-card__monogram--admin': m.adminOnly }" aria-hidden="true">
              {{ initials(m.name) }}
            </span>
            <UiBadge v-if="m.debugWarning" tone="warning">Requiere HTTPS</UiBadge>
            <UiBadge v-else-if="m.adminOnly" tone="purple">Solo administradores</UiBadge>
            <UiBadge v-else tone="success">Disponible</UiBadge>
          </div>

          <div class="module-card__body">
            <h3 class="module-card__title">{{ m.name }}</h3>
            <p class="module-card__host">{{ formatHost(m.entryUrl) }}</p>
            <p class="module-card__meta">Acceso único con tu sesión institucional</p>
            <UiAlert v-if="m.debugWarning" tone="warning">{{ m.debugWarning }}</UiAlert>
          </div>

          <div class="module-card__footer">
            <UiButton
              class="module-card__action"
              :disabled="busy || Boolean(m.debugWarning)"
              @click="launch(m.id)"
            >
              <span>Abrir módulo</span>
              <span aria-hidden="true">→</span>
            </UiButton>
          </div>
        </UiCard>
      </div>
    </section>

    <UiLayout v-if="admin && activeTab === 'admin'" kind="stack">
      <UiCard
        :title="form.id ? 'Editar módulo' : 'Registrar módulo'"
        description="Registra el sitio base HTTPS de cada aplicación institucional."
      >
        <form class="admin-form" @submit.prevent="save">
          <UiLayout kind="fields">
            <UiField v-model="form.name" label="Nombre" required maxlength="150" />
            <UiField v-model="form.entryUrl" label="URL del sitio" type="url" required placeholder="https://modulo.monclova.tecnm.mx" />
          </UiLayout>
          <UiLayout kind="row">
            <UiToggle v-model="form.isActive" label="Módulo activo" />
            <UiToggle v-model="form.adminOnly" label="Solo administradores" />
          </UiLayout>
          <UiLayout kind="row">
            <UiButton :disabled="busy" type="submit">{{ form.id ? 'Guardar cambios' : 'Registrar módulo' }}</UiButton>
            <UiButton v-if="form.id" variant="secondary" type="button" @click="form = emptyForm()">Cancelar edición</UiButton>
          </UiLayout>
        </form>
        <UiAlert v-if="key" tone="info" title="Clave generada (una sola vez)" class="admin-key-alert">
          <p>Guarda esta clave ahora; no volverá a mostrarse:</p>
          <div class="admin-key-row">
            <code>{{ key }}</code>
            <UiButton variant="secondary" type="button" @click="key = ''">Cerrar</UiButton>
          </div>
        </UiAlert>
      </UiCard>

      <UiCard title="Catálogo de módulos" description="Administra estado, visibilidad y rotación de claves.">
        <p v-if="!catalog.length">Aún no hay módulos registrados.</p>
        <UiTable v-else label="Catálogo de módulos" :columns="catalogColumns" :rows="catalog">
          <template #cell-name="{ row }">
            <div class="catalog-name">
              <strong>{{ row.name }}</strong>
              <p v-if="row.debugWarning" class="catalog-warning">{{ row.debugWarning }}</p>
            </div>
          </template>
          <template #cell-entryUrl="{ row }">
            <span class="catalog-host">{{ formatHost(row.entryUrl) }}</span>
          </template>
          <template #cell-isActive="{ row }">
            <UiBadge :tone="row.isActive ? 'success' : 'warning'">{{ row.isActive ? 'Activo' : 'Inactivo' }}</UiBadge>
          </template>
          <template #cell-adminOnly="{ row }">
            <UiBadge :tone="row.adminOnly ? 'purple' : 'info'">
              {{ row.adminOnly ? 'Solo administradores' : 'General' }}
            </UiBadge>
          </template>
          <template #cell-id="{ row }">
            <div class="table-actions">
              <UiButton variant="secondary" :disabled="busy" @click="edit(row)">Editar</UiButton>
              <UiButton variant="secondary" :disabled="busy" @click="rotate(row.id)">Reemplazar clave</UiButton>
            </div>
          </template>
        </UiTable>
      </UiCard>

      <UiLayout kind="grid">
        <UiCard title="Asignaciones por usuario" description="Consulta o revoca accesos individuales.">
          <form class="inline-search" @submit.prevent="findUsers">
            <UiField v-model="search" label="Buscar usuario" placeholder="Nombre o correo institucional…" />
            <UiButton type="submit" :disabled="busy">Buscar</UiButton>
          </form>
          <UiField
            :model-value="selectedUser"
            as="select"
            label="Usuario"
            :options="userOptions"
            :disabled="busy"
            @update:model-value="onSelectUser"
          />
          <ul v-if="assignments.length" class="assignment-list">
            <li v-for="m in assignments" :key="m.id" class="assignment-item">
              <div class="assignment-item__info">
                <strong>{{ m.name }}</strong>
                <div class="assignment-item__badges">
                  <UiBadge :tone="m.isActive ? 'success' : 'warning'">
                    {{ m.isActive ? 'Con acceso' : 'Sin acceso' }}
                  </UiBadge>
                  <UiBadge v-if="m.moduleActive === false" tone="danger">Módulo inactivo</UiBadge>
                </div>
              </div>
              <UiButton variant="secondary" :disabled="busy" @click="toggleAssignment(m)">
                {{ m.isActive ? 'Desactivar acceso' : 'Activar acceso' }}
              </UiButton>
            </li>
          </ul>
        </UiCard>

        <UiCard title="Asignaciones por módulo" description="Activa o desactiva acceso por lote.">
          <UiField
            :model-value="selectedModule"
            as="select"
            label="Módulo"
            :options="moduleOptions"
            :disabled="busy"
            @update:model-value="onSelectModule"
          />
          <template v-if="selectedModule">
            <UiField v-model="moduleUserFilter" label="Filtrar usuarios" placeholder="Nombre o correo…" />
            <ul class="assignment-list">
              <li v-for="u in filteredModuleUsers" :key="u.id" class="assignment-item">
                <label class="option assignment-check">
                  <input v-model="selected" type="checkbox" :value="u.id" />
                  <span>{{ name(u) }} — {{ u.googleEmail || u.microsoftEmail }}</span>
                </label>
                <UiBadge :tone="u.isActive ? 'success' : 'warning'">
                  {{ u.isActive ? 'Activo' : 'Inactivo' }}
                </UiBadge>
              </li>
            </ul>
            <UiLayout kind="row" class="bulk-actions">
              <UiButton :disabled="busy || !selected.length" @click="bulk('selected', true)">
                Activar seleccionados
              </UiButton>
              <UiButton variant="secondary" :disabled="busy || !selected.length" @click="bulk('selected', false)">
                Desactivar seleccionados
              </UiButton>
              <UiButton variant="secondary" :disabled="busy" @click="bulk('all', true)">
                Activar todos los existentes
              </UiButton>
              <UiButton variant="secondary" :disabled="busy" @click="bulk('all', false)">
                Desactivar todos los existentes
              </UiButton>
            </UiLayout>
          </template>
        </UiCard>
      </UiLayout>
    </UiLayout>

    <UiDialog v-model="confirmation" title="Confirmar operación">
      <p>Confirma que deseas continuar con esta operación.</p>
      <template #actions>
        <UiButton @click="confirmation = false; pending()">Confirmar</UiButton>
        <UiButton variant="secondary" @click="confirmation = false">Cancelar</UiButton>
      </template>
    </UiDialog>
  </div>
</template>

<style scoped>
.modules-panel {
  display: grid;
  gap: 24px;
}

.modules-tabs {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
}

.modules-section {
  display: grid;
  gap: 20px;
}

.modules-toolbar {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: 16px 24px;
}

.modules-toolbar__title {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
}

.modules-toolbar__search {
  width: min(100%, 320px);
}

.modules-toolbar__search :deep(.field) {
  margin-bottom: 0;
}

.modules-empty {
  text-align: center;
  padding: 40px 24px;
}

.modules-empty p {
  margin: 0 auto;
}

.modules-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 280px), 1fr));
  gap: 24px;
}

.module-card {
  display: flex;
  flex-direction: column;
  gap: 16px;
  border-top: 4px solid var(--color-primary);
  transition: border-color 160ms ease, transform 160ms ease, box-shadow 160ms ease;
}

.module-card:hover {
  border-color: var(--color-border-medium);
  border-top-color: var(--color-primary-hover);
  transform: translateY(-2px);
  box-shadow: var(--floating-shadow);
}

.module-card--admin {
  border-top-color: var(--color-accent);
}

.module-card--admin:hover {
  border-top-color: var(--color-accent);
}

.module-card--warning {
  border-top-color: var(--color-warning);
}

.module-card__top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.module-card__monogram {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 40px;
  border-radius: 10px;
  background: var(--color-primary-subtle);
  color: var(--color-primary);
  font-size: 14px;
  font-weight: 700;
  letter-spacing: .04em;
  flex-shrink: 0;
}

:global([data-theme="dark"] .module-card__monogram) {
  color: var(--color-info);
}

.module-card__monogram--admin {
  background: var(--color-accent-light);
  color: var(--color-accent);
}

.module-card__body {
  display: grid;
  gap: 6px;
  flex: 1;
  align-content: start;
}

.module-card__title {
  font-size: 18px;
  font-weight: 600;
  line-height: 1.3;
  color: var(--color-text-primary);
  overflow-wrap: anywhere;
}

.module-card__host {
  font-size: 13px;
  font-weight: 500;
  color: var(--color-text-secondary);
  overflow-wrap: anywhere;
}

.module-card__meta {
  font-size: 12px;
  color: var(--color-text-muted);
  margin-top: 2px;
}

.module-card__footer {
  padding-top: 12px;
  border-top: 1px solid var(--color-border-light);
}

.module-card__action {
  display: inline-flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  width: 100%;
}

.admin-form {
  display: grid;
  gap: 16px;
}

.admin-key-alert {
  margin-top: 20px;
}

.admin-key-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 12px;
  margin-top: 8px;
}

.admin-key-row code {
  overflow-wrap: anywhere;
  font-size: 13px;
}

.catalog-name {
  display: grid;
  gap: 4px;
  white-space: normal;
  min-width: 180px;
}

.catalog-warning {
  font-size: 12px;
  color: var(--color-warning-text);
}

.catalog-host {
  color: var(--color-text-secondary);
  font-size: 13px;
}

.table-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.inline-search {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  gap: 12px;
  align-items: end;
  margin-bottom: 16px;
}

.inline-search :deep(.field) {
  margin-bottom: 0;
}

.assignment-list {
  list-style: none;
  padding: 0;
  margin: 16px 0 0;
  display: grid;
  gap: 12px;
}

.assignment-item {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding-bottom: 12px;
  border-bottom: 1px solid var(--color-border-light);
}

.assignment-item:last-child {
  border-bottom: 0;
  padding-bottom: 0;
}

.assignment-item__info {
  display: grid;
  gap: 6px;
  min-width: 0;
}

.assignment-item__badges {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.assignment-check {
  flex: 1;
  min-width: 180px;
}

.bulk-actions {
  margin-top: 16px;
}

@media (max-width: 640px) {
  .inline-search {
    grid-template-columns: 1fr;
  }
}

@media (prefers-reduced-motion: reduce) {
  .module-card {
    transition: none;
  }
  .module-card:hover {
    transform: none;
  }
}
</style>
