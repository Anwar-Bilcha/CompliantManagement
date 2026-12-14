import { useEffect } from 'react';
import { useLocation } from 'react-router';

const PREFIX = 'gcmp.return:';

/** Remembers the full URL (filters, sort, page) of a listing page for the current session. */
export function useRememberListingUrl(): void {
  const location = useLocation();
  useEffect(() => {
    try {
      sessionStorage.setItem(PREFIX + location.pathname, location.pathname + location.search);
    } catch {
      /* ignore */
    }
  }, [location.pathname, location.search]);
}

/** Link target that restores the listing state when returning from a detail page (spec §9.4). */
export function useReturnPath(path: string): string {
  try {
    return sessionStorage.getItem(PREFIX + path) ?? path;
  } catch {
    return path;
  }
}
