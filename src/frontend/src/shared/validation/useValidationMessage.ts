import { useCallback } from 'react';
import { useTranslation } from 'react-i18next';
import type { UiFieldDefinition, ValidationError } from './engine';
import { useFormatters } from '../../core/localization/format';

/** Turns validation codes into localized, actionable messages (spec §24 B "understandable and actionable"). */
export function useValidationMessage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  return useCallback(
    (error: ValidationError | null | undefined, def?: Pick<UiFieldDefinition, 'patternMessage'>): string | null => {
      if (!error) return null;
      if (error.code === 'pattern' && def?.patternMessage) return def.patternMessage;
      const params: Record<string, unknown> = { ...error.params };
      for (const key of ['max', 'min']) {
        const v = params[key];
        if (typeof v === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(v)) params[key] = fmt.date(v);
      }
      return t(`validation.${error.code}`, { ...params, defaultValue: t('validation.pattern') });
    },
    [t, fmt],
  );
}
