import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import en from '../../locales/en/common.json';
import { configureApi } from '../api/client';
import type { LanguageInfo } from '../api/contracts';

/** Languages that ship with UI resources. Others (e.g. Harari) fall back through the tenant's chain. */
export const UI_LANGUAGES = ['en', 'am', 'om'] as const;
export const LANGUAGE_STORAGE_KEY = 'gcmp.language';

function initialLanguage(): string {
  try {
    const stored = localStorage.getItem(LANGUAGE_STORAGE_KEY);
    if (stored) return stored;
  } catch {
    /* storage unavailable */
  }
  const nav = typeof navigator !== 'undefined' ? navigator.language.slice(0, 2) : 'en';
  return (UI_LANGUAGES as readonly string[]).includes(nav) ? nav : 'en';
}

/**
 * English ships in the main bundle; other UI languages are code-split and loaded on demand so users
 * download only the resources they need (spec §18). Additional languages are added here as resources
 * only — no feature component changes (spec §11.2).
 */
const LOADERS: Record<string, () => Promise<{ default: Record<string, unknown> }>> = {
  am: () => import('../../locales/am/common.json'),
  om: () => import('../../locales/om/common.json'),
};
const loaded = new Set<string>(['en']);

function fallbackChain(lng: string): string[] {
  const fb = i18n.options?.fallbackLng;
  const chain = fb && typeof fb === 'object' && !Array.isArray(fb) ? ((fb as Record<string, string[]>)[lng] ?? []) : [];
  return [lng, ...chain];
}

/** Loads the UI resources for a language and its fallbacks (e.g. har → am → en). */
export async function ensureLanguageResources(lng: string): Promise<void> {
  await Promise.all(
    fallbackChain(lng)
      .filter((code) => !loaded.has(code) && LOADERS[code])
      .map(async (code) => {
        const mod = await LOADERS[code]();
        loaded.add(code);
        // Deep-merge without overwriting tenant terminology that may already be registered.
        i18n.addResourceBundle(code, 'common', mod.default, true, false);
      }),
  );
}

void i18n.use(initReactI18next).init({
  resources: { en: { common: en } },
  lng: initialLanguage(),
  fallbackLng: 'en',
  defaultNS: 'common',
  ns: ['common'],
  interpolation: { escapeValue: false },
  returnNull: false,
  react: { useSuspense: false, bindI18n: 'languageChanged loaded', bindI18nStore: 'added' },
});

configureApi({ language: i18n.language });
void ensureLanguageResources(i18n.language);
i18n.on('languageChanged', (lng) => {
  configureApi({ language: lng });
  void ensureLanguageResources(lng);
});

/** Applies the tenant's per-language UI fallback chains (e.g. har → am → en). */
export function applyLanguageFallbacks(languages: LanguageInfo[]): void {
  const map: Record<string, string[]> = { default: ['en'] };
  for (const lang of languages) {
    const chain = lang.uiFallback.filter((code) => code !== lang.code);
    map[lang.code] = chain.length ? [...chain, ...(chain.includes('en') ? [] : ['en'])] : ['en'];
  }
  i18n.options.fallbackLng = map;
  void ensureLanguageResources(i18n.language);
}

/** Merges tenant terminology (e.g. { 'terms.complaint': 'ቅሬታ' }) over the bundled `terms.*` keys. */
export function applyTerminology(language: string, terminology: Record<string, string>): void {
  const nested: Record<string, unknown> = {};
  for (const [path, value] of Object.entries(terminology)) {
    const parts = path.split('.');
    let node = nested;
    parts.forEach((part, idx) => {
      if (idx === parts.length - 1) node[part] = value;
      else node = (node[part] as Record<string, unknown>) ?? (node[part] = {});
    });
  }
  if (Object.keys(nested).length) i18n.addResourceBundle(language, 'common', nested, true, true);
}

export default i18n;
