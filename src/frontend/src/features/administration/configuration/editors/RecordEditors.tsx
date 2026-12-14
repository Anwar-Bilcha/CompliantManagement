import { useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Pencil, Plus, Trash } from 'lucide-react';
import { Button } from '../../../../design-system/components/Button';
import { ConfirmationDialog, Dialog } from '../../../../design-system/components/Dialog';
import { EmptyState } from '../../../../design-system/patterns/States';
import { FormBuilder } from '../../../../shared/components/forms/FormBuilder';
import { focusFirstError, useFormState } from '../../../../shared/hooks/useFormState';
import { getPath, setPath } from '../../../../shared/utilities/paths';
import type { UiFieldDefinition } from '../../../../shared/validation/engine';

export type ConfigRecord = Record<string, unknown>;

function flatten(record: ConfigRecord, fields: UiFieldDefinition[]): Record<string, unknown> {
  const values: Record<string, unknown> = {};
  for (const f of fields) values[f.key] = getPath(record, f.key) ?? (f.type === 'multiselect' ? [] : f.type === 'checkbox' ? false : null);
  return values;
}

/** Edits a single configuration object (e.g. branding) with the shared FormBuilder. Dot-path keys supported. */
export function RecordForm({ record, fields, onChange, readOnly, idPrefix }: { record: ConfigRecord; fields: UiFieldDefinition[]; onChange: (next: ConfigRecord) => void; readOnly: boolean; idPrefix: string }) {
  const values = useMemo(() => flatten(record, fields), [record, fields]);
  return <FormBuilder fields={fields} values={values} onChange={(key, value) => onChange(setPath(record, key, value))} scope={{}} idPrefix={idPrefix} disabled={readOnly} />;
}

export interface RecordColumn { key: string; header: string; render: (item: ConfigRecord) => ReactNode }

export interface RecordListEditorProps {
  id: string;
  title: string;
  itemName: string;
  items: ConfigRecord[];
  onChange: (items: ConfigRecord[]) => void;
  fields: UiFieldDefinition[];
  columns: RecordColumn[];
  keyField?: string;
  readOnly: boolean;
  newItem?: () => ConfigRecord;
  /** Nested editors inside the record dialog (e.g. subcategories of a category). */
  renderExtra?: (draft: ConfigRecord, setDraft: (next: ConfigRecord) => void) => ReactNode;
  description?: ReactNode;
}

/**
 * Generic schema-driven list editor used by every configuration section (DRY): a table of records,
 * and a dialog form built from field definitions. Codes must be unique within the list.
 */
export function RecordListEditor({ id, title, itemName, items, onChange, fields, columns, keyField = 'code', readOnly, newItem, renderExtra, description }: RecordListEditorProps) {
  const { t } = useTranslation();
  const [editingIndex, setEditingIndex] = useState<number | 'new' | null>(null);
  const [deleting, setDeleting] = useState<number | null>(null);

  const labelOf = (item: ConfigRecord) => String(getPath(item, keyField) ?? '');

  return (
    <section className="stack" aria-labelledby={`${id}-title`}>
      <div className="spread">
        <div className="stack-sm">
          <h3 id={`${id}-title`}>{title}</h3>
          {description && <p className="text-small text-muted">{description}</p>}
        </div>
        {!readOnly && (
          <Button variant="secondary" icon={<Plus size={18} aria-hidden="true" />} onClick={() => setEditingIndex('new')}>
            {t('admin.config.editor.add', { item: itemName })}
          </Button>
        )}
      </div>
      {items.length === 0 ? (
        <EmptyState title={t('admin.config.editor.empty')} />
      ) : (
        <div className="table-wrap">
          <table className="table">
            <caption className="visually-hidden">{title}</caption>
            <thead>
              <tr>
                {columns.map((c) => (
                  <th key={c.key} scope="col">{c.header}</th>
                ))}
                <th scope="col" className="table__cell--end"><span className="visually-hidden">{t('listing.rowActions')}</span></th>
              </tr>
            </thead>
            <tbody>
              {items.map((item, index) => (
                <tr key={`${labelOf(item)}-${index}`}>
                  {columns.map((c) => (
                    <td key={c.key}>{c.render(item)}</td>
                  ))}
                  <td className="table__cell--end nowrap">
                    <Button variant="ghost" iconOnly size="sm" onClick={() => setEditingIndex(index)} aria-label={`${readOnly ? t('actions.view') : t('actions.edit')}: ${labelOf(item)}`} icon={<Pencil size={16} aria-hidden="true" />} />
                    {!readOnly && <Button variant="ghost" iconOnly size="sm" onClick={() => setDeleting(index)} aria-label={`${t('actions.remove')}: ${labelOf(item)}`} icon={<Trash size={16} aria-hidden="true" />} />}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="text-xs text-muted">{t('admin.config.editor.items', { count: items.length })}</p>

      {editingIndex !== null && (
        <RecordDialog
          id={id}
          itemName={itemName}
          record={editingIndex === 'new' ? newItem?.() ?? {} : items[editingIndex]}
          isNew={editingIndex === 'new'}
          fields={fields}
          keyField={keyField}
          existingCodes={items.filter((_, i) => i !== editingIndex).map(labelOf)}
          readOnly={readOnly}
          renderExtra={renderExtra}
          onCancel={() => setEditingIndex(null)}
          onSave={(record) => {
            onChange(editingIndex === 'new' ? [...items, record] : items.map((it, i) => (i === editingIndex ? record : it)));
            setEditingIndex(null);
          }}
        />
      )}
      <ConfirmationDialog
        open={deleting !== null}
        title={t('admin.config.editor.deleteItem', { item: itemName })}
        message={t('admin.config.editor.confirmDelete', { name: deleting !== null ? labelOf(items[deleting]) : '' })}
        tone="danger"
        confirmLabel={t('actions.remove')}
        onCancel={() => setDeleting(null)}
        onConfirm={() => {
          onChange(items.filter((_, i) => i !== deleting));
          setDeleting(null);
        }}
      />
    </section>
  );
}

function RecordDialog({ id, itemName, record, isNew, fields, keyField, existingCodes, readOnly, renderExtra, onCancel, onSave }: {
  id: string;
  itemName: string;
  record: ConfigRecord;
  isNew: boolean;
  fields: UiFieldDefinition[];
  keyField: string;
  existingCodes: string[];
  readOnly: boolean;
  renderExtra?: (draft: ConfigRecord, setDraft: (next: ConfigRecord) => void) => ReactNode;
  onCancel: () => void;
  onSave: (record: ConfigRecord) => void;
}) {
  const { t } = useTranslation();
  const [draft, setDraft] = useState<ConfigRecord>(record);
  const form = useFormState<Record<string, unknown>>({});
  const effectiveFields = useMemo(() => fields.map((f) => (f.key === keyField && !isNew ? { ...f, readOnly: true } : readOnly ? { ...f, readOnly: true } : f)), [fields, keyField, isNew, readOnly]);
  const values = useMemo(() => flatten(draft, effectiveFields), [draft, effectiveFields]);
  const idPrefix = `${id}-rec-`;

  const save = (event: React.FormEvent) => {
    event.preventDefault();
    const extra: Record<string, string | undefined> = {};
    const code = String(getPath(draft, keyField) ?? '').trim();
    if (code && existingCodes.includes(code)) extra[keyField] = t('admin.config.editor.duplicateCode');
    const errors = form.validate(effectiveFields, {}, extra, values);
    if (Object.values(errors).some(Boolean)) {
      focusFirstError(errors, idPrefix, effectiveFields.map((f) => f.key));
      return;
    }
    onSave(draft);
  };

  return (
    <Dialog
      open
      wide
      onClose={onCancel}
      title={isNew ? t('admin.config.editor.newItem', { item: itemName }) : t('admin.config.editor.editItem', { item: itemName })}
      footer={
        <>
          <Button variant="secondary" onClick={onCancel}>{readOnly ? t('actions.close') : t('actions.cancel')}</Button>
          {!readOnly && <Button type="submit" form={`${idPrefix}form`} variant="primary">{t('actions.done')}</Button>}
        </>
      }
    >
      <form id={`${idPrefix}form`} className="stack" noValidate onSubmit={save}>
        <FormBuilder fields={effectiveFields} values={values} onChange={(key, value) => { setDraft((d) => setPath(d, key, value)); form.setErrors((e) => ({ ...e, [key]: undefined })); }} errors={form.errors} scope={{}} idPrefix={idPrefix} />
      </form>
      {/* Nested editors live outside the <form> so their own dialogs never create nested forms. */}
      {renderExtra?.(draft, setDraft)}
    </Dialog>
  );
}
