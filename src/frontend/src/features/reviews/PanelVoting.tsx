import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { CircleCheck, Users } from 'lucide-react';
import { api, newIdempotencyKey } from '../../core/api/client';
import type { ComplaintDetail, PanelState } from '../../core/api/contracts';
import { describeError } from '../../core/error-handling/errors';
import { useToast } from '../../core/notifications/ToastProvider';
import { Alert } from '../../design-system/components/Alert';
import { Badge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { ConfirmationDialog } from '../../design-system/components/Dialog';
import { CharacterCounter, FormField } from '../../design-system/components/forms/FormField';
import { RadioGroup, TextArea } from '../../design-system/components/forms/controls';

/**
 * Review panel participation (SRS §7.5): conflict-of-interest declaration before voting,
 * independent votes, and — once concluded — outcome, tally and dissenting opinions.
 */
export function PanelVoting({ panel, onUpdated }: { panel: PanelState; onUpdated: (detail: ComplaintDetail) => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const [hasConflict, setHasConflict] = useState<string | null>(null);
  const [statement, setStatement] = useState('');
  const [vote, setVote] = useState<string | null>(null);
  const [opinion, setOpinion] = useState('');
  const [errors, setErrors] = useState<Record<string, string | undefined>>({});
  const [busy, setBusy] = useState(false);
  const [confirmVote, setConfirmVote] = useState(false);
  const me = panel.me;

  const declare = async (event: React.FormEvent) => {
    event.preventDefault();
    const next: Record<string, string | undefined> = {};
    if (!hasConflict) next.conflict = t('validation.requiredSelect');
    if (hasConflict === 'yes' && statement.trim().length < 10) next.statement = t('validation.minLength', { min: 10 });
    setErrors(next);
    if (Object.values(next).some(Boolean)) return;
    setBusy(true);
    try {
      const detail = await api.post<ComplaintDetail>(`/panels/${panel.id}/conflict`, { hasConflict: hasConflict === 'yes', statement: statement.trim() || null }, { idempotencyKey: newIdempotencyKey() });
      toast.success(t('panel.declarationSaved'));
      onUpdated(detail);
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  const castVote = async () => {
    setBusy(true);
    try {
      const detail = await api.post<ComplaintDetail>(`/panels/${panel.id}/vote`, { option: vote, opinion: opinion.trim() || null }, { idempotencyKey: newIdempotencyKey() });
      toast.success(t('panel.voteSaved'));
      setConfirmVote(false);
      onUpdated(detail);
    } catch (err) {
      setConfirmVote(false);
      toast.error(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  const voteLabel = (code: string | null) => panel.voteOptions.find((o) => o.value === code)?.label ?? code ?? '';

  return (
    <section className="stack" aria-labelledby="panel-title" style={{ borderBlockStart: '1px solid var(--color-border)', paddingBlockStart: 'var(--space-4)' }}>
      <div className="stack-sm">
        <h3 id="panel-title" className="cluster"><Users size={18} aria-hidden="true" /> {t('panel.title')}</h3>
        <span className="text-small text-muted">{t('panel.size', { size: panel.size, rule: panel.majorityRule })}</span>
      </div>
      <ul className="stack-sm" style={{ listStyle: 'none', margin: 0, padding: 0 }} aria-label={t('panel.members')}>
        {panel.members.map((m) => (
          <li key={m.userId} className="spread text-small">
            <span>
              {m.name} <span className="text-muted">({m.role === 'chair' ? t('panel.chair') : t('panel.member')})</span>
            </span>
            <span className="cluster">
              <Badge tone={m.conflict === 'cleared' ? 'success' : m.conflict === 'conflict' ? 'danger' : 'neutral'}>{t(`panel.conflict.${m.conflict}`)}</Badge>
              {m.conflict === 'cleared' && <Badge tone={m.hasVoted ? 'info' : 'neutral'} icon={m.hasVoted ? <CircleCheck size={14} aria-hidden="true" /> : undefined}>{m.hasVoted ? t('panel.voted') : t('panel.notVoted')}</Badge>}
            </span>
          </li>
        ))}
      </ul>

      {panel.status === 'voting' && me && me.conflict === 'pending' && (
        <form className="stack" noValidate onSubmit={declare}>
          <strong>{t('panel.declareTitle')}</strong>
          <p className="text-small text-muted">{t('panel.declareIntro')}</p>
          <FormField id="coi-choice" label={t('panel.declareTitle')} hideLabel group required error={errors.conflict}>
            {(aria) => (
              <RadioGroup name="coi" value={hasConflict} onChange={setHasConflict} describedBy={aria['aria-describedby']} options={[{ value: 'no', label: t('panel.noConflict') }, { value: 'yes', label: t('panel.hasConflict') }]} />
            )}
          </FormField>
          {hasConflict === 'yes' && (
            <FormField id="coi-statement" label={t('panel.statement')} required error={errors.statement}>
              {(aria) => <TextArea {...aria} rows={3} value={statement} maxLength={2000} onChange={(e) => setStatement(e.target.value)} />}
            </FormField>
          )}
          <Button type="submit" variant="primary" loading={busy} style={{ alignSelf: 'flex-start' }}>{t('panel.submitDeclaration')}</Button>
        </form>
      )}

      {me?.conflict === 'conflict' && <Alert tone="warning">{t('panel.conflictRecused')}</Alert>}

      {panel.status === 'voting' && me?.conflict === 'cleared' && !me.vote && (
        <form
          className="stack"
          noValidate
          onSubmit={(e) => {
            e.preventDefault();
            const next: Record<string, string | undefined> = {};
            if (!vote) next.vote = t('validation.requiredSelect');
            if (opinion.trim().length < 10) next.opinion = t('validation.minLength', { min: 10 });
            setErrors(next);
            if (!Object.values(next).some(Boolean)) setConfirmVote(true);
          }}
        >
          <strong>{t('panel.voteTitle')}</strong>
          <p className="text-small text-muted">{t('panel.voteIntro')}</p>
          <FormField id="panel-vote" label={t('panel.voteTitle')} hideLabel group required error={errors.vote}>
            {(aria) => <RadioGroup name="vote" value={vote} onChange={setVote} options={panel.voteOptions} describedBy={aria['aria-describedby']} />}
          </FormField>
          <FormField id="panel-opinion" label={t('panel.opinion')} help={t('panel.opinionHelp')} required error={errors.opinion} footer={<CharacterCounter value={opinion} max={5000} />}>
            {(aria) => <TextArea {...aria} rows={4} value={opinion} maxLength={5050} onChange={(e) => setOpinion(e.target.value)} />}
          </FormField>
          <Button type="submit" variant="primary" style={{ alignSelf: 'flex-start' }}>{t('panel.castVote')}</Button>
        </form>
      )}

      {me?.vote && <Alert tone="success" role="status">{t('panel.yourVote', { vote: voteLabel(me.vote) })}</Alert>}
      {panel.status === 'voting' && me?.vote && <p className="text-small text-muted">{t('panel.waiting')}</p>}

      {panel.status === 'concluded' && (
        <div className="stack-sm">
          <Alert tone="info" title={t('panel.concluded')}>
            {panel.outcome && <p>{t('panel.outcome')}: <strong>{panel.outcome.label}</strong></p>}
          </Alert>
          {panel.tally && (
            <ul className="stack-sm" aria-label={t('panel.tally')}>
              {panel.tally.map((x) => (
                <li key={x.option.code}>{x.option.label}: {x.count}</li>
              ))}
            </ul>
          )}
          {!!panel.dissentingOpinions?.length && (
            <div className="stack-sm">
              <strong>{t('panel.dissenting')}</strong>
              {panel.dissentingOpinions.map((d, i) => (
                <blockquote key={i} className="timeline__remarks" style={{ margin: 0 }}>
                  <strong>{d.member}</strong> ({d.vote}): {d.opinion}
                </blockquote>
              ))}
            </div>
          )}
        </div>
      )}

      <ConfirmationDialog open={confirmVote} title={t('panel.castVote')} message={t('panel.confirmVote')} busy={busy} onConfirm={() => void castVote()} onCancel={() => setConfirmVote(false)} />
    </section>
  );
}
