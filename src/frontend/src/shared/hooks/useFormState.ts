import { useCallback, useRef, useState } from 'react';
import { useFormatters } from '../../core/localization/format';
import { validateFields, type UiFieldDefinition, type ValidationErrors } from '../validation/engine';
import { useValidationMessage } from '../validation/useValidationMessage';
import type { RuleScope } from '../utilities/rules';

export type FieldErrors = Record<string, string | undefined>;

/**
 * Generic form state used by every form (spec §23 rule 4 — no duplicated validation logic).
 * Holds values, localized field errors, allowed-option registries and focuses the first invalid field.
 */
export function useFormState<T extends Record<string, unknown>>(initial: T) {
  const [values, setValuesState] = useState<T>(initial);
  const [errors, setErrors] = useState<FieldErrors>({});
  const allowedOptions = useRef<Record<string, string[]>>({});
  const toMessage = useValidationMessage();
  const fmt = useFormatters();

  const setValue = useCallback((key: string, value: unknown) => {
    setValuesState((prev) => ({ ...prev, [key]: value }));
    setErrors((prev) => (prev[key] ? { ...prev, [key]: undefined } : prev));
  }, []);

  const setValues = useCallback((next: T | ((prev: T) => T)) => setValuesState(next), []);

  const registerOptions = useCallback((key: string, options: string[]) => {
    allowedOptions.current[key] = options;
  }, []);

  /** Validates the given definitions; returns localized errors (empty when valid) and stores them. */
  const validate = useCallback(
    (defs: UiFieldDefinition[], scope: RuleScope, extra?: FieldErrors, current?: Record<string, unknown>): FieldErrors => {
      const v = current ?? values;
      const raw: ValidationErrors = validateFields(defs, v, { today: fmt.todayIso(), allowedOptions: allowedOptions.current }, scope);
      const next: FieldErrors = {};
      for (const def of defs) {
        if (raw[def.key]) next[def.key] = toMessage(raw[def.key], def) ?? undefined;
      }
      for (const [k, m] of Object.entries(extra ?? {})) if (m) next[k] = m;
      setErrors(next);
      return next;
    },
    [values, fmt, toMessage],
  );

  const reset = useCallback((next: T) => {
    setValuesState(next);
    setErrors({});
  }, []);

  return { values, setValue, setValues, errors, setErrors, validate, registerOptions, reset };
}

/** Moves focus to the first invalid control so keyboard and screen-reader users land on it (spec §5.8). */
export function focusFirstError(errors: FieldErrors, idPrefix: string, order?: string[]): void {
  const keys = (order ?? Object.keys(errors)).filter((k) => errors[k]);
  if (!keys.length) return;
  window.setTimeout(() => {
    const id = `${idPrefix}${keys[0]}`;
    const el = document.getElementById(id) ?? document.querySelector<HTMLElement>(`#${CSS.escape(id)}-group input, #${CSS.escape(id)}-group textarea, #${CSS.escape(id)}-group select`);
    el?.focus();
    el?.scrollIntoView?.({ block: 'center', behavior: 'smooth' });
  }, 0);
}
