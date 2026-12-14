import { ensureContrastOnWhite, shade, tint } from '../../design-system/themes/color';
import type { PublicTenantProfile } from '../api/contracts';

/**
 * Applies tenant branding by overriding ONLY the permitted brand tokens (spec §22).
 * Colours that would not give accessible contrast with white text are darkened automatically.
 */
export function applyBranding(profile: PublicTenantProfile): void {
  const root = document.documentElement;
  const b = profile.branding;
  const set = (name: string, value: string) => root.style.setProperty(name, value);

  const primary = ensureContrastOnWhite(b.primaryColor);
  if (primary) {
    set('--brand-primary', primary);
    set('--brand-primary-hover', shade(primary, 0.14));
    set('--brand-primary-active', shade(primary, 0.28));
    set('--brand-primary-soft', tint(primary, 0.9));
  }
  const secondary = ensureContrastOnWhite(b.secondaryColor);
  if (secondary) {
    set('--brand-secondary', secondary);
    set('--brand-secondary-soft', tint(secondary, 0.9));
  }
  const accent = ensureContrastOnWhite(b.accentColor);
  if (accent) {
    set('--brand-accent', accent);
    set('--brand-accent-soft', tint(accent, 0.88));
  }
  if (b.fontFamily && /^[\w\s-]+$/.test(b.fontFamily)) {
    set('--font-family-base', `'${b.fontFamily}', 'Inter', 'Noto Sans Ethiopic', system-ui, sans-serif`);
  } else {
    root.style.removeProperty('--font-family-base');
  }

  setLink('icon', b.faviconUrl ?? b.logoUrl ?? '/favicon.svg');
  setLink('manifest', `/api/v1/public/tenant/manifest.webmanifest?tenant=${encodeURIComponent(profile.tenantId)}`);
  const themeMeta = document.querySelector<HTMLMetaElement>('meta[name="theme-color"]');
  if (themeMeta && primary) themeMeta.content = primary;
}

function setLink(rel: string, href: string): void {
  let link = document.querySelector<HTMLLinkElement>(`link[rel="${rel}"]`);
  if (!link) {
    link = document.createElement('link');
    link.rel = rel;
    document.head.appendChild(link);
  }
  if (link.getAttribute('href') !== href) link.href = href;
}
