import { useTranslation } from 'react-i18next';
import { WifiOff } from 'lucide-react';
import { useOnlineStatus } from './useOnlineStatus';

export function OfflineBanner() {
  const online = useOnlineStatus();
  const { t } = useTranslation();
  if (online) return null;
  return (
    <div className="banner banner--offline" role="status">
      <WifiOff size={18} aria-hidden="true" />
      <span>{t('offline.banner')}</span>
    </div>
  );
}
