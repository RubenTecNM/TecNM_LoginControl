<script setup lang="ts">
import axios from 'axios'
import { computed, ref, watch } from 'vue'
import { UiAlert, UiButton, UiDialog, UiField } from '../../../shared/components'
import {
  STUDENT_CAREERS,
  STUDENT_SEMESTERS,
  updateStudentProfile,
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

const career = ref('')
const semester = ref('')
const careerError = ref('')
const semesterError = ref('')
const formError = ref('')
const saving = ref(false)

const careerOptions = computed(() => [
  { value: '', label: 'Selecciona tu carrera' },
  ...STUDENT_CAREERS.map(item => ({ value: item, label: item })),
])

const semesterOptions = computed(() => [
  { value: '', label: 'Selecciona tu semestre' },
  ...STUDENT_SEMESTERS.map(item => ({ value: String(item), label: `Semestre ${item}` })),
])

function syncFromProps(student: StudentProfile) {
  const validCareer = student.career && STUDENT_CAREERS.includes(student.career as (typeof STUDENT_CAREERS)[number])
    ? student.career
    : ''
  career.value = validCareer
  semester.value = student.semester !== null && student.semester >= 1 && student.semester <= 14
    ? String(student.semester)
    : ''
  careerError.value = ''
  semesterError.value = ''
  formError.value = ''
}

watch(() => props.student, syncFromProps, { immediate: true })
watch(open, isOpen => {
  if (isOpen) syncFromProps(props.student)
})

async function handleSubmit() {
  if (saving.value) return
  careerError.value = ''
  semesterError.value = ''
  formError.value = ''

  if (!career.value) {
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
      career: career.value,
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
      <UiField
        label="Matrícula"
        :model-value="student.enrollmentNumber"
        readonly
        disabled
      />
      <UiField
        v-model="career"
        as="select"
        label="Carrera"
        :options="careerOptions"
        :error="careerError"
        :disabled="saving"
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
      <UiButton type="submit" form="student-registration-form" :loading="saving" :disabled="saving">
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
