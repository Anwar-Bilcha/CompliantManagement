import type { ReactNode } from 'react';
import { useAuth } from '../auth/AuthProvider';

interface PermissionGuardProps {
  /** Rendered when the user holds this permission… */
  permission?: string;
  /** …or any of these. */
  anyOf?: readonly string[];
  fallback?: ReactNode;
  children: ReactNode;
}

/**
 * Permission-aware rendering (spec §19). This is presentation only — the backend
 * independently authorizes every operation (spec §9.2, §17).
 */
export function PermissionGuard({ permission, anyOf, fallback = null, children }: PermissionGuardProps) {
  const { hasPermission, hasAnyPermission } = useAuth();
  const allowed = (permission ? hasPermission(permission) : true) && (anyOf ? hasAnyPermission(anyOf) : true);
  return <>{allowed ? children : fallback}</>;
}
