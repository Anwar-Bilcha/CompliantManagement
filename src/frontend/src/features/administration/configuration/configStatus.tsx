import { useTranslation } from 'react-i18next';
import type { ConfigStatus, Tone } from '../../../core/api/contracts';
import { Badge } from '../../../design-system/components/Badge';

const TONES: Record<ConfigStatus, Tone> = {
  Draft: 'neutral',
  Validated: 'info',
  PendingApproval: 'warning',
  Approved: 'accent',
  Active: 'success',
  Archived: 'neutral',
};

export function ConfigStatusBadge({ status }: { status: ConfigStatus }) {
  const { t } = useTranslation();
  return <Badge tone={TONES[status]}>{t(`admin.config.statuses.${status}`)}</Badge>;
}

export function ValidityBadge({ isValid }: { isValid: boolean | null }) {
  const { t } = useTranslation();
  if (isValid === null) return <Badge>{t('admin.config.notValidated')}</Badge>;
  return <Badge tone={isValid ? 'success' : 'danger'}>{isValid ? t('admin.config.valid') : t('admin.config.invalid')}</Badge>;
}
