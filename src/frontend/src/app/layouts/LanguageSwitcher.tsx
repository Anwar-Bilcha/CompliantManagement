import { useTranslation } from 'react-i18next';
import { Languages } from 'lucide-react';
import { Button } from '../../design-system/components/Button';
import { Menu } from '../../design-system/components/Menu';
import { useLocale } from '../../core/localization/LocaleProvider';
import { useAuth } from '../../core/auth/AuthProvider';

/** Language switcher listing only the tenant's configured languages (spec §11.2). */
export function LanguageSwitcher({ compact }: { compact?: boolean }) {
  const { t } = useTranslation();
  const { languages, languageInfo, setLanguage } = useLocale();
  const { status, updatePreferences } = useAuth();
  if (languages.length < 2) return null;
  return (
    <Menu
      label={t('language.switch')}
      trigger={(props) => (
        <Button {...props} variant="ghost" iconOnly={compact} icon={<Languages size={20} aria-hidden="true" />} aria-label={t('language.current', { name: languageInfo.nativeName })}>
          {!compact && <span lang={languageInfo.code}>{languageInfo.nativeName}</span>}
        </Button>
      )}
      items={languages.map((lang) => ({
        key: lang.code,
        label: lang.nativeName,
        checked: lang.code === languageInfo.code,
        onSelect: () => {
          setLanguage(lang.code);
          if (status === 'authenticated') void updatePreferences({ preferredLanguage: lang.code });
        },
      }))}
    />
  );
}
