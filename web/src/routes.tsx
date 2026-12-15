import React from 'react'

export interface RouteDef {
  path: string
  component: React.LazyExoticComponent<React.ComponentType>
  perms?: string[]
}

const L = (f: () => Promise<{ default: React.ComponentType }>) => React.lazy(f)

/** All app routes. Permissions are enforced again by the API (UI only hides). */
export const routes: RouteDef[] = [
  { path: '/', component: L(() => import('./pages/HomePage')) },
  { path: '/profile', component: L(() => import('./pages/ProfilePage')) },
  { path: '/notifications', component: L(() => import('./pages/NotificationsPage')) },
  { path: '/admin/users', component: L(() => import('./pages/admin/UsersPage')), perms: ['system.users.view'] },
  { path: '/admin/departments', component: L(() => import('./pages/admin/DepartmentsPage')), perms: ['system.departments.manage', 'system.users.view'] },
  { path: '/admin/roles', component: L(() => import('./pages/admin/RolesPage')), perms: ['system.roles.manage'] },
  { path: '/admin/audit', component: L(() => import('./pages/admin/AuditPage')), perms: ['system.audit.view'] },
  { path: '/admin/settings', component: L(() => import('./pages/admin/SettingsPage')), perms: ['system.settings.manage'] },
]
