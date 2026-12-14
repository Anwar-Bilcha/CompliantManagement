import type { ReactNode } from 'react';
import { Card } from '../components/Card';

/** Consistent section of a record detail page (spec §13). */
export function DetailSection({ id, title, actions, children }: { id: string; title: ReactNode; actions?: ReactNode; children: ReactNode }) {
  return (
    <Card id={id} title={title} actions={actions}>
      {children}
    </Card>
  );
}
