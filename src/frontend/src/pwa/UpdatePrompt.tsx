import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { RefreshCw } from 'lucide-react';
import { Button } from '../design-system/components/Button';

type UpdateFn = (reload?: boolean) => Promise<void>;

/**
 * Service-worker registration with a user-controlled update (spec §10.4): a new version is
 * announced, but the page is only refreshed when the user chooses — never mid-operation.
 */
export function UpdatePrompt() {
  const { t } = useTranslation();
  const [update, setUpdate] = useState<UpdateFn | null>(null);
  const [dismissed, setDismissed] = useState(false);

  useEffect(() => {
    if (import.meta.env.DEV || !('serviceWorker' in navigator)) return;
    let cancelled = false;
    void import('virtual:pwa-register').then(({ registerSW }) => {
      if (cancelled) return;
      const updateSW = registerSW({
        immediate: true,
        onNeedRefresh() {
          setUpdate(() => updateSW);
          setDismissed(false);
        },
        onRegisterError() {
          /* the app keeps working without offline shell support */
        },
      });
    });
    return () => {
      cancelled = true;
    };
  }, []);

  if (!update || dismissed) return null;
  return (
    <div className="banner banner--update" role="status" aria-live="polite">
      <span>{t('pwa.updateAvailable')}</span>
      <Button size="sm" variant="primary" icon={<RefreshCw size={16} aria-hidden="true" />} onClick={() => void update(true)}>
        {t('pwa.updateNow')}
      </Button>
      <Button size="sm" variant="ghost" style={{ color: 'inherit' }} onClick={() => setDismissed(true)}>
        {t('pwa.later')}
      </Button>
    </div>
  );
}
