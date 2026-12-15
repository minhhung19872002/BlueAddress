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
  { path: '/houses', component: L(() => import('./pages/houses/HousesPage')), perms: ['house.view'] },
  { path: '/houses/new', component: L(() => import('./pages/houses/HouseFormPage')), perms: ['house.create'] },
  { path: '/houses/:id', component: L(() => import('./pages/houses/HouseDetailPage')), perms: ['house.view'] },
  { path: '/houses/:id/edit', component: L(() => import('./pages/houses/HouseFormPage')), perms: ['house.update', 'survey.task.execute'] },
  { path: '/warnings', component: L(() => import('./pages/warnings/WarningsPage')), perms: ['house.view'] },
  { path: '/import', component: L(() => import('./pages/import/ImportPage')), perms: ['catalog.import'] },
  { path: '/street-reconcile', component: L(() => import('./pages/catalog/StreetReconcilePage')), perms: ['catalog.streets.manage'] },
  { path: '/plans', component: L(() => import('./pages/plans/PlansPage')), perms: ['plan.view'] },
  { path: '/plans/:id', component: L(() => import('./pages/plans/PlanDetailPage')), perms: ['plan.view'] },
  { path: '/map', component: L(() => import('./pages/map/MapPage')), perms: ['house.view'] },
  { path: '/admin-units', component: L(() => import('./pages/catalog/AdminUnitsPage')), perms: ['catalog.adminunits.manage', 'catalog.streets.view'] },
  { path: '/streets', component: L(() => import('./pages/catalog/StreetsPage')), perms: ['catalog.streets.view'] },
  { path: '/street-signs', component: L(() => import('./pages/catalog/StreetSignsPage')), perms: ['catalog.streets.view'] },
  { path: '/catalogs', component: L(() => import('./pages/catalog/CatalogsPage')), perms: ['catalog.lists.manage'] },
  { path: '/admin/users', component: L(() => import('./pages/admin/UsersPage')), perms: ['system.users.view'] },
  { path: '/admin/departments', component: L(() => import('./pages/admin/DepartmentsPage')), perms: ['system.departments.manage', 'system.users.view'] },
  { path: '/admin/roles', component: L(() => import('./pages/admin/RolesPage')), perms: ['system.roles.manage'] },
  { path: '/admin/audit', component: L(() => import('./pages/admin/AuditPage')), perms: ['system.audit.view'] },
  { path: '/admin/settings', component: L(() => import('./pages/admin/SettingsPage')), perms: ['system.settings.manage'] },
]
