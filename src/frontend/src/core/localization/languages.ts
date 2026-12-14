import type { LanguageInfo } from '../api/contracts';

/**
 * Language metadata used only when no tenant profile is available (platform administration pages)
 * and to offer default-language choices when creating a tenant. Mirrors configuration/platform/platform.json.
 * Tenant pages always use the languages returned by the tenant profile.
 */
export const PLATFORM_LANGUAGES: LanguageInfo[] = [
  { code: 'en', name: 'English', nativeName: 'English', direction: 'ltr', script: 'Latn', locale: 'en-GB', uiFallback: [] },
  { code: 'am', name: 'Amharic', nativeName: 'አማርኛ', direction: 'ltr', script: 'Ethi', locale: 'am-ET', uiFallback: ['en'] },
  { code: 'om', name: 'Afaan Oromoo', nativeName: 'Afaan Oromoo', direction: 'ltr', script: 'Latn', locale: 'om-ET', uiFallback: ['en'] },
  { code: 'har', name: 'Harari', nativeName: 'ሐረሪ', direction: 'ltr', script: 'Ethi', locale: 'am-ET', uiFallback: ['am', 'en'] },
  { code: 'ti', name: 'Tigrinya', nativeName: 'ትግርኛ', direction: 'ltr', script: 'Ethi', locale: 'ti-ET', uiFallback: ['am', 'en'] },
  { code: 'so', name: 'Somali', nativeName: 'Soomaali', direction: 'ltr', script: 'Latn', locale: 'so-ET', uiFallback: ['en'] },
  { code: 'ar', name: 'Arabic', nativeName: 'العربية', direction: 'rtl', script: 'Arab', locale: 'ar', uiFallback: ['en'] },
];

export const DEFAULT_UI_LANGUAGES = PLATFORM_LANGUAGES.filter((l) => ['en', 'am', 'om'].includes(l.code));
