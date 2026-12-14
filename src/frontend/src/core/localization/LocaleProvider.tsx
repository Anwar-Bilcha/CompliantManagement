import { createContext, useCallback, useContext, useEffect, useMemo, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useQueryClient } from '@tanstack/react-query';
import { useTenant } from '../configuration/TenantProvider';
import type { LanguageInfo } from '../api/contracts';
import { DEFAULT_UI_LANGUAGES } from './languages';
import { LANGUAGE_STORAGE_KEY } from './i18n';

interface LocaleContextValue {
  language: string;
  languages: LanguageInfo[];
  languageInfo: LanguageInfo;
  locale: string;
  direction: 'ltr' | 'rtl';
  timezone: string;
  calendar: 'ethiopic' | 'gregory';
  setLanguage: (code: string) => void;
}

const LocaleContext = createContext<LocaleContextValue | null>(null);

export function LocaleProvider({ children }: { children: ReactNode }) {
  const { i18n } = useTranslation();
  const { profile } = useTenant();
  const queryClient = useQueryClient();
  const language = i18n.language;
  const languages = profile?.languages?.length ? profile.languages : DEFAULT_UI_LANGUAGES;
  const languageInfo = languages.find((l) => l.code === language) ?? languages[0];

  const setLanguage = useCallback(
    (code: string) => {
      if (code === i18n.language) return;
      try {
        localStorage.setItem(LANGUAGE_STORAGE_KEY, code);
      } catch {
        /* ignore */
      }
      void i18n.changeLanguage(code).then(() => {
        // Backend-localized labels (categories, statuses, actions…) must be reloaded in the new language.
        void queryClient.invalidateQueries({ predicate: (q) => q.queryKey[0] !== 'public-tenant' });
      });
    },
    [i18n, queryClient],
  );

  // Switch to the tenant default when the active language is not offered by the tenant.
  useEffect(() => {
    if (!profile) return;
    if (!profile.languages.some((l) => l.code === i18n.language)) {
      void i18n.changeLanguage(profile.defaultLanguage);
    }
  }, [profile, i18n]);

  useEffect(() => {
    const html = document.documentElement;
    html.lang = languageInfo.code;
    html.dir = languageInfo.direction;
    html.dataset.script = languageInfo.script;
  }, [languageInfo]);

  const value = useMemo<LocaleContextValue>(
    () => ({
      language,
      languages,
      languageInfo,
      locale: languageInfo.locale || language,
      direction: languageInfo.direction,
      timezone: profile?.timezone ?? Intl.DateTimeFormat().resolvedOptions().timeZone,
      calendar: profile?.calendar ?? 'gregory',
      setLanguage,
    }),
    [language, languages, languageInfo, profile, setLanguage],
  );

  return <LocaleContext.Provider value={value}>{children}</LocaleContext.Provider>;
}

export function useLocale(): LocaleContextValue {
  const ctx = useContext(LocaleContext);
  if (!ctx) throw new Error('useLocale must be used inside LocaleProvider');
  return ctx;
}
