import type { RouteRecordRaw } from 'vue-router'

export const sessionRoutes: RouteRecordRaw[] = [
  {
    path: '',
    name: 'home',
    component: () => import('./views/SessionView.vue'),
    meta: { title: 'Inicio' },
  },
  {
    path: 'aviso-de-privacidad',
    name: 'privacy-notice',
    component: () => import('./views/PrivacyNoticeView.vue'),
    meta: { title: 'Aviso de privacidad' },
  },
]
