import { lazy, type ComponentType } from 'react';
import { createBrowserRouter, Navigate, type RouteObject } from 'react-router';
import { AuthenticatedLayout, AuthLayout, PlatformLayout, PublicLayout, RootRedirect } from '../layouts/Layouts';
import { RequirePermission } from '../guards/guards';
import { NotFoundPage } from '../../features/errors/ErrorPages';

/** Lazy-loads a named export so each feature module is split into its own bundle (spec §18). */
function page<T, K extends keyof T>(loader: () => Promise<T>, name: K) {
  return lazy(() => loader().then((m) => ({ default: m[name] as ComponentType<T[K] extends ComponentType<infer P> ? P : object> })));
}

const LoginPage = page(() => import('../../features/auth/LoginPage'), 'LoginPage');
const DashboardPage = page(() => import('../../features/dashboard/DashboardPage'), 'DashboardPage');
const PortalLandingPage = page(() => import('../../features/public-portal/PortalLandingPage'), 'PortalLandingPage');
const SubmitComplaintPage = page(() => import('../../features/public-portal/SubmitComplaintPage'), 'SubmitComplaintPage');
const TrackComplaintPage = page(() => import('../../features/public-portal/TrackComplaintPage'), 'TrackComplaintPage');
const TasksPage = page(() => import('../../features/assignments/TasksPage'), 'TasksPage');
const ComplaintsListPage = page(() => import('../../features/complaints/ComplaintsListPage'), 'ComplaintsListPage');
const NewComplaintPage = page(() => import('../../features/complaints/NewComplaintPage'), 'NewComplaintPage');
const ComplaintDetailPage = page(() => import('../../features/case-management/ComplaintDetailPage'), 'ComplaintDetailPage');
const ReportsPage = page(() => import('../../features/reports/ReportsPage'), 'ReportsPage');
const ReportDetailPage = page(() => import('../../features/reports/ReportDetailPage'), 'ReportDetailPage');
const NotificationsPage = page(() => import('../../features/notifications/NotificationsPage'), 'NotificationsPage');
const UsersPage = page(() => import('../../features/administration/users/UsersPage'), 'UsersPage');
const RolesPage = page(() => import('../../features/administration/roles/RolesPage'), 'RolesPage');
const RoleEditorPage = page(() => import('../../features/administration/roles/RoleEditorPage'), 'RoleEditorPage');
const ConfigVersionsPage = page(() => import('../../features/administration/configuration/ConfigVersionsPage'), 'ConfigVersionsPage');
const ConfigVersionPage = page(() => import('../../features/administration/configuration/ConfigVersionPage'), 'ConfigVersionPage');
const TemplatesPage = page(() => import('../../features/administration/notification-templates/TemplatesPage'), 'TemplatesPage');
const TemplateEditorPage = page(() => import('../../features/administration/notification-templates/TemplateEditorPage'), 'TemplateEditorPage');
const AuditPage = page(() => import('../../features/administration/audit/AuditPage'), 'AuditPage');
const TenantsPage = page(() => import('../../features/platform/TenantsPage'), 'TenantsPage');
const IntegrationsPage = page(() => import('../../features/platform/IntegrationsPage'), 'IntegrationsPage');
const SecurityPage = page(() => import('../../features/account/SecurityPage'), 'SecurityPage');
const DeliveryLogPage = page(() => import('../../features/administration/deliveries/DeliveryLogPage'), 'DeliveryLogPage');
const RetentionPage = page(() => import('../../features/administration/retention/RetentionPage'), 'RetentionPage');
const VerifyDocumentPage = page(() => import('../../features/public-portal/VerifyDocumentPage'), 'VerifyDocumentPage');
const CitizenSignInPage = page(() => import('../../features/public-portal/citizen/CitizenPages'), 'CitizenSignInPage');
const CitizenComplaintsPage = page(() => import('../../features/public-portal/citizen/CitizenPages'), 'CitizenComplaintsPage');
const CitizenComplaintPage = page(() => import('../../features/public-portal/citizen/CitizenPages'), 'CitizenComplaintPage');

function PlatformLogin() {
  return <LoginPage kind="platform" />;
}

export const routes: RouteObject[] = [
  { path: '/', element: <RootRedirect /> },
  {
    element: <PublicLayout />,
    children: [
      { path: '/portal', element: <PortalLandingPage /> },
      { path: '/portal/submit', element: <SubmitComplaintPage /> },
      { path: '/portal/track', element: <TrackComplaintPage /> },
      { path: '/portal/account/sign-in', element: <CitizenSignInPage /> },
      { path: '/portal/account', element: <CitizenComplaintsPage /> },
      { path: '/portal/account/complaints/:id', element: <CitizenComplaintPage /> },
      { path: '/verify/:code', element: <VerifyDocumentPage /> },
    ],
  },
  { element: <AuthLayout />, children: [{ path: '/login', element: <LoginPage /> }] },
  { element: <AuthLayout tenant={false} />, children: [{ path: '/platform/login', element: <PlatformLogin /> }] },
  {
    element: <AuthenticatedLayout />,
    children: [
      { path: '/dashboard', element: <DashboardPage /> },
      { path: '/tasks', element: <RequirePermission permission="tasks.view"><TasksPage /></RequirePermission> },
      { path: '/complaints', element: <RequirePermission permission="complaints.view"><ComplaintsListPage /></RequirePermission> },
      { path: '/complaints/new', element: <RequirePermission permission="complaints.create"><NewComplaintPage /></RequirePermission> },
      { path: '/complaints/:id', element: <RequirePermission permission="complaints.view"><ComplaintDetailPage /></RequirePermission> },
      { path: '/reports', element: <RequirePermission permission="reports.view" module="reporting"><ReportsPage /></RequirePermission> },
      { path: '/reports/:code', element: <RequirePermission permission="reports.view" module="reporting"><ReportDetailPage /></RequirePermission> },
      { path: '/notifications', element: <NotificationsPage /> },
      { path: '/admin/users', element: <RequirePermission permission="admin.users"><UsersPage /></RequirePermission> },
      { path: '/admin/roles', element: <RequirePermission permission="admin.roles"><RolesPage /></RequirePermission> },
      { path: '/admin/roles/new', element: <RequirePermission permission="admin.roles"><RoleEditorPage /></RequirePermission> },
      { path: '/admin/roles/:id', element: <RequirePermission permission="admin.roles"><RoleEditorPage /></RequirePermission> },
      { path: '/admin/configuration', element: <RequirePermission anyOf={['admin.configuration', 'admin.configuration.approve']}><ConfigVersionsPage /></RequirePermission> },
      { path: '/admin/configuration/:id', element: <RequirePermission anyOf={['admin.configuration', 'admin.configuration.approve']}><ConfigVersionPage /></RequirePermission> },
      { path: '/admin/notification-templates', element: <RequirePermission permission="admin.notifications"><TemplatesPage /></RequirePermission> },
      { path: '/admin/notification-templates/new', element: <RequirePermission permission="admin.notifications"><TemplateEditorPage /></RequirePermission> },
      { path: '/admin/notification-templates/:id', element: <RequirePermission permission="admin.notifications"><TemplateEditorPage /></RequirePermission> },
      { path: '/admin/audit', element: <RequirePermission permission="audit.view"><AuditPage /></RequirePermission> },
      { path: '/admin/notification-deliveries', element: <RequirePermission permission="admin.notifications"><DeliveryLogPage /></RequirePermission> },
      { path: '/admin/retention', element: <RequirePermission permission="records.dispose"><RetentionPage /></RequirePermission> },
      { path: '/account/security', element: <SecurityPage /> },
    ],
  },
  {
    element: <PlatformLayout />,
    children: [
      { path: '/platform', element: <Navigate to="/platform/tenants" replace /> },
      { path: '/platform/tenants', element: <TenantsPage /> },
      { path: '/platform/integrations', element: <IntegrationsPage /> },
      { path: '/platform/account/security', element: <SecurityPage /> },
    ],
  },
  { path: '*', element: <NotFoundPage /> },
];

export function createAppRouter() {
  return createBrowserRouter(routes);
}
