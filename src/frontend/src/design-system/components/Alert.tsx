import type { ReactNode } from 'react';
import { CircleCheck, CircleExclamationPoint, Info, TriangleExclamationPoint } from 'lucide-react';

const ICONS = { info: Info, success: CircleCheck, warning: TriangleExclamationPoint, danger: CircleExclamationPoint } as const;

export function Alert({
  tone = 'info',
  title,
  children,
  actions,
  role,
}: {
  tone?: keyof typeof ICONS;
  title?: ReactNode;
  children?: ReactNode;
  actions?: ReactNode;
  role?: 'alert' | 'status';
}) {
  const IconComponent = ICONS[tone];
  return (
    <div className={`alert alert--${tone}`} role={role}>
      <IconComponent size={20} aria-hidden="true" />
      <div className="alert__body">
        {title && <div className="alert__title">{title}</div>}
        {children && <div>{children}</div>}
        {actions && <div className="cluster">{actions}</div>}
      </div>
    </div>
  );
}
