import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Star } from 'lucide-react';
import { api, newIdempotencyKey } from '../../core/api/client';
import type { PublicTrackingResult, ServiceRating } from '../../core/api/contracts';
import { describeError } from '../../core/error-handling/errors';
import { Alert } from '../../design-system/components/Alert';
import { Button } from '../../design-system/components/Button';
import { CharacterCounter, FormField } from '../../design-system/components/forms/FormField';
import { TextArea } from '../../design-system/components/forms/controls';

/**
 * Optional 1–5 star rating of the service (after submission, and again once the decision is issued). Stars are radio
 * buttons, so the control works with a keyboard and screen readers.
 */
export function RatingWidget({ referenceNumber, trackingCode, stage, existing, question, onRated }: {
  referenceNumber: string;
  trackingCode: string;
  stage: 'intake' | 'decision';
  existing?: ServiceRating | null;
  question: string;
  onRated?: (result: PublicTrackingResult) => void;
}) {
  const { t } = useTranslation();
  const name = useId();
  const [stars, setStars] = useState<number>(existing?.stars ?? 0);
  const [comment, setComment] = useState(existing?.comment ?? '');
  const [editing, setEditing] = useState(!existing);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState(false);

  if (!editing && existing) {
    return (
      <div className="cluster">
        <span>{t('rating.yours', { stars: existing.stars })}</span>
        <Button variant="link" size="sm" onClick={() => setEditing(true)}>{t('rating.change')}</Button>
      </div>
    );
  }

  const submit = async () => {
    if (stars < 1) {
      setError(t('rating.chooseStars'));
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const result = await api.post<PublicTrackingResult>('/public/complaints/rating',
        { referenceNumber, trackingCode, stage, stars, comment: comment.trim() || null }, { auth: false, idempotencyKey: newIdempotencyKey() });
      setDone(true);
      setEditing(false);
      onRated?.(result);
    } catch (err) {
      setError(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="stack">
      <fieldset className="stack-sm" style={{ border: 0, padding: 0, margin: 0 }}>
        <legend className="field__label">{question}</legend>
        <div className="cluster" role="radiogroup" aria-label={t('rating.legend')}>
          {[1, 2, 3, 4, 5].map((n) => (
            <label key={n} className="rating-star" title={t('rating.stars', { count: n })}>
              <input type="radio" className="visually-hidden" name={name} value={n} checked={stars === n} onChange={() => setStars(n)} />
              <Star size={28} aria-hidden="true" fill={n <= stars ? 'var(--tone-warning-fg, #b26a00)' : 'none'} color="var(--tone-warning-fg, #b26a00)" />
              <span className="visually-hidden">{t('rating.stars', { count: n })}</span>
            </label>
          ))}
        </div>
      </fieldset>
      <FormField id={`${name}-comment`} label={t('rating.comment')} footer={<CharacterCounter value={comment} max={1000} />}>
        {(aria) => <TextArea {...aria} rows={3} maxLength={1000} value={comment} onChange={(e) => setComment(e.target.value)} />}
      </FormField>
      {error && <Alert tone="danger" role="alert">{error}</Alert>}
      {done && <Alert tone="success" role="status">{t('rating.thanks')}</Alert>}
      <Button variant="secondary" onClick={() => void submit()} loading={busy} style={{ alignSelf: 'flex-start' }}>{t('rating.submit')}</Button>
    </div>
  );
}
