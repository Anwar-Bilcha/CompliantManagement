import { useTranslation } from 'react-i18next';
import { Alert } from '../../../design-system/components/Alert';

export interface SummaryError { key: string; label: string; message: string }

/** Form-level error summary linking to each invalid field (spec §5.7). */
export function ErrorSummary({ errors, idPrefix }: { errors: SummaryError[]; idPrefix: string }) {
  const { t } = useTranslation();
  if (!errors.length) return null;
  return (
    <Alert tone="danger" title={t('validation.summaryTitle')} role="alert">
      <p>{t('validation.summaryCount', { count: errors.length })}</p>
      <ul>
        {errors.map((e) => (
          <li key={e.key}>
            <a
              href={`#${idPrefix}${e.key}`}
              onClick={(event) => {
                event.preventDefault();
                const el = document.getElementById(`${idPrefix}${e.key}`) ?? document.querySelector<HTMLElement>(`#${CSS.escape(idPrefix + e.key)}-group input`);
                el?.focus();
              }}
            >
              {e.label}: {e.message}
            </a>
          </li>
        ))}
      </ul>
    </Alert>
  );
}
