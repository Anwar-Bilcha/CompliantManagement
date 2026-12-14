import { useEffect } from 'react';
import { useTenant } from '../../core/configuration/TenantProvider';

export function useDocumentTitle(title: string | null | undefined): void {
  const { profile } = useTenant();
  useEffect(() => {
    const suffix = profile?.shortName ?? profile?.name;
    document.title = [title, suffix].filter(Boolean).join(' · ') || 'GCMP';
  }, [title, profile]);
}
