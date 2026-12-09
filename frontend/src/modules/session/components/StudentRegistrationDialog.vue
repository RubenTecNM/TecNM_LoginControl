<script setup lang="ts">
import axios from 'axios'
import { computed, ref, watch } from 'vue'
import { UiAlert, UiButton, UiDialog, UiField } from '../../../shared/components'
import {
  getStudentCareers,
  STUDENT_SEMESTERS,
  updateStudentProfile,
  type StudentCareer,
  type StudentProfile,
} from '../api/session'

const props = defineProps<{
  student: StudentProfile
}>()

const open = defineModel<boolean>({ default: false })

const emit = defineEmits<{
  updated: [student: StudentProfile]
  invalidSession: []
}>()

const careerId = ref('')
const semester = ref('')
const careers = ref<StudentCareer[]>([])
const loadingCareers = ref(false)
const careersLoaded = ref(false)
const careersError = ref('')
const careerError = ref('')
const semesterError = ref('')
const formError = ref('')
const saving = ref(false)

const careerOptions = computed(() => [
  { value: '', label: loadingCareers.value ? 'Cargando carreras…' : 'Selecciona tu carrera' },
  ...careers.value.map(item => ({ value: item.id, label: item.name })),
])

const semesterOptions = computed(() => [
  { value: '', label: 'Selecciona tu semestre' },
  ...STUDENT_SEMESTERS.map(item => ({ value: String(item), label: `Semestre ${item}` })),
])

function syncFromProps(student: StudentProfile) {
  careerId.value = student.careerId ?? ''
  semester.value = student.semester !== null && student.semester >= 1 && student.semester <= 14
    ? String(student.semester)
    : ''
  careerError.value = ''
  semesterError.value = ''
  formError.value = ''
}

async function loadCareers(force = false) {
  if (loadingCareers.value || (careersLoaded.value && !force)) return
  loadingCareers.value = true
  careersError.value = ''
  try {
    careers.value = await getStudentCareers()
    careersLoaded.value = true
  } catch (cause) {
    if (axios.isAxiosError(cause)) {
      if (cause.response?.status === 401) {
        open.value = false
        emit('invalidSession')
        return
      }
      const message = (cause.response?.data as { message?: string } | undefined)?.message
      careersError.value = message || 'No fue posible cargar el catálogo de carreras. Inténtalo nuevamente.'
    } else {
      careersError.value = 'No fue posible cargar el catálogo de carreras. Inténtalo nuevamente.'
    }
  } finally {
    loadingCareers.value = false
  }
}

watch(() => props.student, syncFromProps, { immediate: true })
watch(open, isOpen => {
  if (isOpen) {
    syncFromProps(props.student)
    void loadCareers()
  }
}, { immediate: true })

async function handleSubmit() {
  if (saving.value || loadingCareers.value) return
  careerError.value = ''
  semesterError.value = ''
  formError.value = ''

  if (!careerId.value) {
    careerError.value = 'Selecciona una carrera del catálogo institucional.'
  }

  const parsedSemester = Number(semester.value)
  if (!Number.isInteger(parsedSemester) || parsedSemester < 1 || parsedSemester > 14) {
    semesterError.value = 'Selecciona un semestre válido entre 1 y 14.'
  }

  if (careerError.value || semesterError.value) return

  saving.value = true
  try {
    const updated = await updateStudentProfile({
      careerId: careerId.value,
      semester: parsedSemester,
    })
    open.value = false
    emit('updated', updated)
  } catch (cause) {
    if (axios.isAxiosError(cause)) {
      if (cause.response?.status === 401) {
        open.value = false
        emit('invalidSession')
        return
      }
      const message = (cause.response?.data as { message?: string } | undefined)?.message
      formError.value = message || 'No fue posible guardar tus datos de alumno. Inténtalo nuevamente.'
    } else {
      formError.value = 'No fue posible guardar tus datos de alumno. Inténtalo nuevamente.'
    }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <UiDialog v-model="open" title="Completa tu registro de alumno" class="student-dialog">
    <p class="student-dialog__lead">
      Tu cuenta de alumno tiene datos escolares pendientes. Selecciona tu carrera y semestre para completar tu registro.
    </p>
    <form id="student-registration-form" class="student-dialog__form" novalidate @submit.prevent="handleSubmit">
      <UiAlert v-if="formError" tone="danger">{{ formError }}</UiAlert>
      <UiAlert v-if="careersError" tone="danger">
        <div class="student-dialog__retry">
          <span>{{ careersError }}</span>
          <UiButton type="button" variant="secondary" :disabled="loadingCareers || saving" @click="loadCareers(true)">
            Reintentar
          </UiButton>
        </div>
      </UiAlert>
      <UiField
        label="Matrícula"
        :model-value="student.enrollmentNumber"
        readonly
        disabled
      />
      <UiField
        v-model="careerId"
        as="select"
        label="Carrera"
        :options="careerOptions"
        :error="careerError"
        :disabled="saving || loadingCareers"
        required
      />
      <UiField
        v-model="semester"
        as="select"
        label="Semestre"
        :options="semesterOptions"
        :error="semesterError"
        :disabled="saving"
        required
      />
    </form>
    <template #actions>
      <UiButton type="button" variant="secondary" :disabled="saving" @click="open = false">
        Más tarde
      </UiButton>
      <UiButton type="submit" form="student-registration-form" :loading="saving" :disabled="saving || loadingCareers || Boolean(careersError)">
        Guardar registro
      </UiButton>
    </template>
  </UiDialog>
</template>

<style scoped>
.student-dialog__lead {
  margin: 12px 0 20px;
  color: var(--color-text-secondary);
}

.student-dialog__form {
  display: grid;
  gap: 16px;
  margin-bottom: 24px;
}

.student-dialog__retry {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 12px;
}

.student-dialog :deep(.row) {
  justify-content: flex-end;
  flex-wrap: wrap;
}

@media (max-width: 480px) {
  .student-dialog :deep(.row) {
    flex-direction: column-reverse;
    align-items: stretch;
  }

  .student-dialog :deep(.row button) {
    width: 100%;
  }
}
</style>
