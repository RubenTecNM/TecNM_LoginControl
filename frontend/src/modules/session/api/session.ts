import { http } from '../../../shared/api/http'

export interface StudentCareer {
  id: string
  name: string
}

export interface StudentProfile {
  enrollmentNumber: string
  careerId: string | null
  careerName: string | null
  semester: number | null
}

export interface Session {
  user: {
    id: string
    firstNames: string
    paternalLastName: string
    maternalLastName: string | null
    userType: { code: string; name: string }
    student: StudentProfile | null
  }
  expiresAt: string
}

export const STUDENT_SEMESTERS = Array.from({ length: 14 }, (_, index) => index + 1)

export async function getSession(): Promise<Session> {
  const response = await http.get<Session>('/session', { withCredentials: true })
  return response.data
}

export async function getStudentCareers(): Promise<StudentCareer[]> {
  const response = await http.get<StudentCareer[]>('/session/careers', { withCredentials: true })
  return response.data
}

export async function updateStudentProfile(payload: { careerId: string; semester: number }): Promise<StudentProfile> {
  const response = await http.put<StudentProfile>('/session/student', payload, { withCredentials: true })
  return response.data
}

export async function logout(): Promise<void> {
  await http.post('/session/logout', undefined, { withCredentials: true })
}

export function login(provider: 'google' | 'microsoft'): void {
  window.location.assign(`${http.defaults.baseURL}/session/login/${provider}`)
}
