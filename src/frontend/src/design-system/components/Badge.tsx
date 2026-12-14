import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Clock, TriangleExclamationPoint } from 'lucide-react';
import type { PriorityRef, StatusRef, Tone } from '../../core/api/contracts';
import { Icon } from './Icon';

export function Badge({ tone = 'neutral', icon, children, title }: { tone?: Tone | null; icon?: ReactNode; children: ReactNode; title?: string }) {
  return (
    <span className={`badge badge--${tone ?? 'neutral'}`} title={title}>
      {icon}
      <span>{children}</span>
    </span>
  );
}

/**
 * Central status presentation (spec §3.4). Colour, icon and label always come from the tenant
 * status definition, and the text label is always visible — status is never colour-only (spec §16).
 */
export function StatusBadge({ status }: { status: StatusRef | null | undefined }) {
  if (!status) return null;
  return (
    <Badge tone={status.tone} icon={<Icon iconName={status.icon} size={14} />}>
      {status.label}
    </Badge>
  );
}

export function PriorityBadge({ priority }: { priority: PriorityRef | null | undefined }) {
  if (!priority) return null;
  const urgent = priority.tone === 'danger' || priority.tone === 'warning';
  return (
    <Badge tone={priority.tone} icon={urgent ? <TriangleExclamationPoint size={14} aria-hidden="true" /> : undefined}>
      {priority.label}
    </Badge>
  );
}

export function OverdueBadge() {
  const { t } = useTranslation();
  return (
    <Badge tone="danger" icon={<Clock size={14} aria-hidden="true" />}>
      {t('common.overdue')}
    </Badge>
  );
}

export function CountBadge({ count, label }: { count: number; label: string }) {
  if (!count) return null;
  return (
    <span className="count-badge" aria-label={label}>
      {count > 99 ? '99+' : count}
    </span>
  );
}
