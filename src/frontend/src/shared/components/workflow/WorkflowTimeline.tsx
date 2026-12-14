import { useTranslation } from 'react-i18next';
import { ArrowRight, Circle, FileText, Gavel, GitBranch, MessageSquare, Paperclip, Scale, Send, UserCheck, Users } from 'lucide-react';
import type { TimelineEntry, TimelineKind } from '../../../core/api/contracts';
import { useFormatters } from '../../../core/localization/format';
import { EmptyState } from '../../../design-system/patterns/States';

const ICONS: Record<TimelineKind, typeof Circle> = {
  submission: Send,
  transition: GitBranch,
  assignment: UserCheck,
  note: MessageSquare,
  evidence: Paperclip,
  decision: Gavel,
  appeal: Scale,
  panel: Users,
  system: FileText,
};

/** Read-only chronological workflow history (spec §6.4). */
export function WorkflowTimeline({ entries }: { entries: TimelineEntry[] }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  if (!entries.length) return <EmptyState title={t('timeline.empty')} />;
  return (
    <ol className="timeline">
      {entries.map((entry) => {
        const Icon = ICONS[entry.kind] ?? Circle;
        return (
          <li key={entry.id} className="timeline__item">
            <span className="timeline__icon" title={t(`timeline.kinds.${entry.kind}`)}>
              <Icon size={18} aria-hidden="true" />
            </span>
            <div className="timeline__content">
              <span className="timeline__title">{entry.action}</span>
              <span className="timeline__meta">
                <time dateTime={entry.at}>{fmt.dateTime(entry.at)}</time> · {entry.actor} · <span className="visually-hidden">{t(`timeline.kinds.${entry.kind}`)}</span>
              </span>
              {entry.fromStage && entry.toStage && entry.fromStage !== entry.toStage && (
                <span className="timeline__meta cluster">
                  {entry.fromStage} <ArrowRight size={14} className="flip-rtl" aria-label="→" /> {entry.toStage}
                </span>
              )}
              {entry.remarks && <p className="timeline__remarks">{entry.remarks}</p>}
            </div>
          </li>
        );
      })}
    </ol>
  );
}
