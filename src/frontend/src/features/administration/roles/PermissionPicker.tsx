import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import type { PermissionGroup } from '../../../core/api/contracts';

export type GroupState = 'all' | 'some' | 'none';

/** Whether every, some or none of a module's permissions are selected. */
export function groupState(group: PermissionGroup, selected: readonly string[]): GroupState {
  const count = group.permissions.filter((p) => selected.includes(p.code)).length;
  if (count === 0) return 'none';
  return count === group.permissions.length ? 'all' : 'some';
}

/** Selects or clears every permission of one module, leaving the other modules untouched. Keeps catalog order. */
export function toggleGroup(group: PermissionGroup, selected: readonly string[], checked: boolean): string[] {
  const codes = group.permissions.map((p) => p.code);
  return checked ? [...selected, ...codes.filter((c) => !selected.includes(c))] : selected.filter((c) => !codes.includes(c));
}

export function togglePermission(code: string, selected: readonly string[], checked: boolean): string[] {
  return checked ? (selected.includes(code) ? [...selected] : [...selected, code]) : selected.filter((c) => c !== code);
}

/** A checkbox that can also show the "partly selected" state, as used for "select all". */
function SelectAllCheckbox({ id, state, onChange, disabled, label, describedBy }: {
  id: string;
  state: GroupState;
  onChange: (checked: boolean) => void;
  disabled?: boolean;
  label: string;
  describedBy?: string;
}) {
  const ref = useRef<HTMLInputElement>(null);
  useEffect(() => {
    if (ref.current) ref.current.indeterminate = state === 'some';
  }, [state]);
  return (
    <input
      ref={ref}
      id={id}
      type="checkbox"
      checked={state === 'all'}
      aria-label={label}
      aria-describedby={describedBy}
      disabled={disabled}
      onChange={(e) => onChange(e.target.checked)}
    />
  );
}

/**
 * Permission chooser for the role form: one box per module with a "select all" checkbox (showing the partly
 * selected state) and a checkbox per permission. Labels come from the server in the user's language.
 */
export function PermissionPicker({ groups, value, onChange, disabled, idPrefix = 'perm-', describedBy, invalid }: {
  groups: PermissionGroup[];
  value: string[];
  onChange: (value: string[]) => void;
  disabled?: boolean;
  idPrefix?: string;
  describedBy?: string;
  invalid?: boolean;
}) {
  const { t } = useTranslation();
  return (
    <div className="permission-groups">
      {groups.map((group) => {
        const state = groupState(group, value);
        const selectedCount = group.permissions.filter((p) => value.includes(p.code)).length;
        const countId = `${idPrefix}${group.module.code}-count`;
        return (
          <fieldset key={group.module.code} className="permission-group" aria-invalid={invalid || undefined} aria-describedby={describedBy}>
            <legend className="visually-hidden">{group.module.label}</legend>
            <div className="permission-group__header">
              <label className={`check permission-group__all${disabled ? ' check--disabled' : ''}`}>
                <SelectAllCheckbox
                  id={`${idPrefix}${group.module.code}-all`}
                  state={state}
                  disabled={disabled}
                  label={t('admin.roles.selectAllIn', { module: group.module.label })}
                  describedBy={countId}
                  onChange={(checked) => onChange(toggleGroup(group, value, checked))}
                />
                <span className="check__text">
                  <span className="permission-group__title">{group.module.label}</span>
                  <span className="check__description">{t('admin.roles.selectAll')}</span>
                </span>
              </label>
              <span id={countId} className="permission-group__count text-small text-muted">
                {t('admin.roles.selectedOf', { count: selectedCount, total: group.permissions.length })}
              </span>
            </div>
            <div className="permission-group__items">
              {group.permissions.map((p) => (
                <label key={p.code} className={`check${disabled ? ' check--disabled' : ''}`}>
                  <input
                    type="checkbox"
                    id={`${idPrefix}${p.code}`}
                    checked={value.includes(p.code)}
                    disabled={disabled}
                    onChange={(e) => onChange(togglePermission(p.code, value, e.target.checked))}
                  />
                  <span className="check__text">
                    <span>{p.label}</span>
                    {p.description && <span className="check__description">{p.description}</span>}
                  </span>
                </label>
              ))}
            </div>
          </fieldset>
        );
      })}
    </div>
  );
}
