import { Fragment, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { api } from '../../../../core/api/client';
import type { Option, PermissionCatalogEntry } from '../../../../core/api/contracts';
import { useLocale } from '../../../../core/localization/LocaleProvider';
import { Badge } from '../../../../design-system/components/Badge';
import { Card } from '../../../../design-system/components/Card';
import { NativeSelect } from '../../../../design-system/components/forms/controls';
import { LoadingState } from '../../../../design-system/patterns/States';
import type { UiFieldDefinition } from '../../../../shared/validation/engine';
import { RecordForm, RecordListEditor, type ConfigRecord } from './RecordEditors';

export interface SectionEditorProps {
  versionId: string;
  content: ConfigRecord;
  onChange: (next: ConfigRecord) => void;
  readOnly: boolean;
}

type Localized = Record<string, string> | string | null | undefined;

/** Reads a sibling section of the same version (e.g. roles for the permission matrix). */
export function useSectionContent(versionId: string, section: string) {
  return useQuery({
    queryKey: ['config-section', versionId, section],
    queryFn: () => api.get<{ section: string; content: ConfigRecord }>(`/admin/configuration/versions/${versionId}/sections/${section}`),
    staleTime: 30_000,
  });
}

function useLanguages() {
  const { languages } = useLocale();
  return useMemo(() => languages.map((l) => ({ code: l.code, label: l.nativeName })), [languages]);
}

/** Displays a localized configuration text in the current UI language with sensible fallbacks. */
export function useLoc() {
  const { language } = useLocale();
  return (value: Localized): string => {
    if (!value) return '';
    if (typeof value === 'string') return value;
    return value[language] ?? value.en ?? Object.values(value)[0] ?? '';
  };
}

const CODE_PATTERN = '^[A-Za-z0-9][A-Za-z0-9_-]*$';

function useCommonFields() {
  const { t } = useTranslation();
  const languages = useLanguages();
  return useMemo(
    () => ({
      code: (label = t('admin.config.fields.code')): UiFieldDefinition => ({ key: 'code', type: 'text', label, required: true, maxLength: 64, pattern: CODE_PATTERN, patternMessage: t('validation.codeFormat') }),
      localized: (key: string, label: string, required = true, maxLength = 300): UiFieldDefinition => ({ key, type: 'localized', label, required, maxLength, languages }),
    }),
    [t, languages],
  );
}

const asArray = (value: unknown): ConfigRecord[] => (Array.isArray(value) ? (value as ConfigRecord[]) : []);
const optionsFrom = (items: ConfigRecord[], loc: (v: Localized) => string, labelKey = 'label', valueKey = 'code'): Option[] =>
  items.map((i) => ({ value: String(i[valueKey]), label: `${loc(i[labelKey] as Localized) || String(i[valueKey])} (${String(i[valueKey])})` }));

// ---------------------------------------------------------------- Branding
export function BrandingEditor({ content, onChange, readOnly }: SectionEditorProps) {
  const { t } = useTranslation();
  const f = useCommonFields();
  const fields = useMemo<UiFieldDefinition[]>(
    () => [
      { key: 'colors.primary', type: 'color', label: t('admin.config.fields.primaryColor'), required: true },
      { key: 'colors.secondary', type: 'color', label: t('admin.config.fields.secondaryColor'), required: true },
      { key: 'colors.accent', type: 'color', label: t('admin.config.fields.accentColor'), required: true },
      f.localized('header.title', t('admin.config.fields.headerTitle')),
      f.localized('header.subtitle', t('admin.config.fields.headerSubtitle'), false),
      f.localized('footer.text', t('admin.config.fields.footerText'), false),
      f.localized('login.title', t('admin.config.fields.loginTitle'), false),
      f.localized('login.message', t('admin.config.fields.loginMessage'), false, 500),
      f.localized('contact.address', t('admin.config.fields.address'), false),
      { key: 'contact.phone', type: 'phone', label: t('admin.config.fields.phone'), required: false, maxLength: 30 },
      { key: 'contact.email', type: 'email', label: t('admin.config.fields.email'), required: false, maxLength: 200 },
      { key: 'contact.website', type: 'url', label: t('admin.config.fields.website'), required: false, maxLength: 300 },
    ],
    [t, f],
  );
  return (
    <div className="stack">
      <p className="text-small text-muted">{t('admin.config.fields.logoNote')}</p>
      <RecordForm record={content} fields={fields} onChange={onChange} readOnly={readOnly} idPrefix="branding-" />
    </div>
  );
}

// ---------------------------------------------------------------- Organization
export function OrganizationEditor({ versionId, content, onChange, readOnly }: SectionEditorProps) {
  const { t } = useTranslation();
  const f = useCommonFields();
  const loc = useLoc();
  const roles = useSectionContent(versionId, 'roles');
  const unitTypes = asArray(content.unitTypes);
  const units = asArray(content.units);
  const roleOptions = optionsFrom(asArray(roles.data?.content.roles), loc, 'name');

  return (
    <div className="stack-lg">
      <RecordListEditor
        id="unit-types"
        title={t('admin.config.unitTypesTitle')}
        itemName={t('admin.config.items.unitType')}
        items={unitTypes}
        onChange={(next) => onChange({ ...content, unitTypes: next })}
        readOnly={readOnly}
        fields={[f.code(), f.localized('label', t('admin.config.fields.label'))]}
        columns={[
          { key: 'code', header: t('admin.config.fields.code'), render: (i) => <span className="mono">{String(i.code)}</span> },
          { key: 'label', header: t('admin.config.fields.label'), render: (i) => loc(i.label as Localized) },
        ]}
      />
      <RecordListEditor
        id="units"
        title={t('admin.config.unitsTitle')}
        itemName={t('admin.config.items.unit')}
        items={units}
        onChange={(next) => onChange({ ...content, units: next })}
        readOnly={readOnly}
        newItem={() => ({ assignmentEligible: true })}
        fields={[
          f.code(),
          f.localized('name', t('admin.config.fields.name')),
          { key: 'type', type: 'select', label: t('admin.config.fields.unitType'), required: true, staticOptions: optionsFrom(unitTypes, loc) },
          { key: 'parent', type: 'select', label: t('admin.config.fields.parentUnit'), required: false, staticOptions: optionsFrom(units, loc, 'name') },
          { key: 'assignmentEligible', type: 'checkbox', label: t('admin.config.fields.assignmentEligible'), required: false },
          { key: 'headRole', type: 'select', label: t('admin.config.fields.headRole'), required: false, staticOptions: roleOptions },
        ]}
        columns={[
          { key: 'code', header: t('admin.config.fields.code'), render: (i) => <span className="mono">{String(i.code)}</span> },
          { key: 'name', header: t('admin.config.fields.name'), render: (i) => loc(i.name as Localized) },
          { key: 'parent', header: t('admin.config.fields.parentUnit'), render: (i) => (i.parent ? String(i.parent) : '—') },
          { key: 'eligible', header: t('admin.config.fields.assignmentEligible'), render: (i) => (i.assignmentEligible ? t('common.yes') : t('common.no')) },
        ]}
      />
    </div>
  );
}

// ---------------------------------------------------------------- Reference data
export function ReferenceDataEditor({ content, onChange, readOnly }: SectionEditorProps) {
  const { t } = useTranslation();
  const f = useCommonFields();
  const loc = useLoc();
  const lists = asArray(content.lists);
  const toneOptions: Option[] = (['neutral', 'info', 'success', 'warning', 'danger', 'accent'] as const).map((v) => ({ value: v, label: t(`admin.config.tones.${v}`) }));

  return (
    <RecordListEditor
      id="ref-lists"
      title={t('admin.config.listsTitle')}
      itemName={t('admin.config.items.list')}
      items={lists}
      onChange={(next) => onChange({ ...content, lists: next })}
      readOnly={readOnly}
      newItem={() => ({ items: [], public: false })}
      fields={[
        f.code(),
        f.localized('label', t('admin.config.fields.listLabel')),
        { key: 'public', type: 'checkbox', label: t('admin.config.fields.public'), required: false },
        { key: 'parentList', type: 'select', label: t('admin.config.fields.parentValue'), required: false, staticOptions: optionsFrom(lists, loc) },
      ]}
      columns={[
        { key: 'code', header: t('admin.config.fields.code'), render: (i) => <span className="mono">{String(i.code)}</span> },
        { key: 'label', header: t('admin.config.fields.listLabel'), render: (i) => loc(i.label as Localized) },
        { key: 'count', header: t('common.details'), render: (i) => t('admin.config.editor.items', { count: asArray(i.items).length }) },
        { key: 'public', header: t('admin.config.fields.public'), render: (i) => (i.public ? t('common.yes') : t('common.no')) },
      ]}
      renderExtra={(draft, setDraft) => {
        const parent = lists.find((l) => l.code === draft.parentList);
        return (
          <RecordListEditor
            id={`ref-items-${String(draft.code ?? 'new')}`}
            title={t('admin.config.listValues', { list: loc(draft.label as Localized) || String(draft.code ?? '') })}
            itemName={t('admin.config.items.listItem')}
            items={asArray(draft.items)}
            onChange={(next) => setDraft({ ...draft, items: next })}
            readOnly={readOnly}
            fields={[
              f.code(),
              f.localized('label', t('admin.config.fields.label')),
              ...(parent ? [{ key: 'parent', type: 'select' as const, label: t('admin.config.fields.parentValue'), required: true, staticOptions: optionsFrom(asArray(parent.items), loc) }] : []),
              { key: 'rank', type: 'number', label: t('admin.config.fields.rank'), required: false, min: 0, max: 1000 },
              { key: 'tone', type: 'select', label: t('admin.config.fields.tone'), required: false, staticOptions: toneOptions },
              { key: 'requiresExplanation', type: 'checkbox', label: t('admin.config.fields.requiresExplanation'), required: false },
            ]}
            columns={[
              { key: 'code', header: t('admin.config.fields.code'), render: (i) => <span className="mono">{String(i.code)}</span> },
              { key: 'label', header: t('admin.config.fields.label'), render: (i) => loc(i.label as Localized) },
              ...(parent ? [{ key: 'parent', header: t('admin.config.fields.parentValue'), render: (i: ConfigRecord) => String(i.parent ?? '—') }] : []),
            ]}
          />
        );
      }}
    />
  );
}

// ---------------------------------------------------------------- Complaint categories
export function CategoriesEditor({ versionId, content, onChange, readOnly }: SectionEditorProps) {
  const { t } = useTranslation();
  const f = useCommonFields();
  const loc = useLoc();
  const workflows = useSectionContent(versionId, 'workflows');
  const organization = useSectionContent(versionId, 'organization');
  const referenceData = useSectionContent(versionId, 'reference-data');
  const types = asArray(content.complaintTypes);
  const categories = asArray(content.categories);
  const refLists = asArray(referenceData.data?.content.lists);
  const priorityItems = asArray(refLists.find((l) => l.code === 'priority')?.items);
  const listOptions: Option[] = [
    ...refLists.map((l) => ({ value: String(l.code), label: `${loc(l.label as Localized)} (${String(l.code)})` })),
    { value: 'organization-units', label: 'organization-units' },
    { value: 'users', label: 'users' },
  ];
  const fieldTypes: Option[] = ['text', 'textarea', 'number', 'date', 'select', 'multiselect', 'checkbox', 'email', 'phone'].map((v) => ({ value: v, label: v }));

  return (
    <div className="stack-lg">
      <RecordListEditor
        id="complaint-types"
        title={t('admin.config.typesTitle')}
        itemName={t('admin.config.items.complaintType')}
        items={types}
        onChange={(next) => onChange({ ...content, complaintTypes: next })}
        readOnly={readOnly}
        fields={[
          f.code(),
          f.localized('label', t('admin.config.fields.label')),
          f.localized('description', t('admin.config.fields.description'), false, 1000),
          { key: 'workflow', type: 'select', label: t('admin.config.fields.workflow'), required: true, staticOptions: optionsFrom(asArray(workflows.data?.content.workflows), loc, 'name') },
        ]}
        columns={[
          { key: 'code', header: t('admin.config.fields.code'), render: (i) => <span className="mono">{String(i.code)}</span> },
          { key: 'label', header: t('admin.config.fields.label'), render: (i) => loc(i.label as Localized) },
          { key: 'workflow', header: t('admin.config.fields.workflow'), render: (i) => <span className="mono">{String(i.workflow ?? '')}</span> },
        ]}
      />
      <RecordListEditor
        id="categories"
        title={t('admin.config.categoriesTitle')}
        itemName={t('admin.config.items.category')}
        items={categories}
        onChange={(next) => onChange({ ...content, categories: next })}
        readOnly={readOnly}
        newItem={() => ({ active: true, subcategories: [], fields: [], requiredAttachments: [] })}
        fields={[
          f.code(),
          { key: 'complaintType', type: 'select', label: t('admin.config.fields.complaintType'), required: true, staticOptions: optionsFrom(types, loc) },
          f.localized('label', t('admin.config.fields.label')),
          f.localized('description', t('admin.config.fields.description'), false, 1000),
          { key: 'referenceCode', type: 'text', label: t('admin.config.fields.referenceCode'), required: true, maxLength: 6, pattern: '^[A-Z0-9]{1,6}$' },
          { key: 'defaultPriority', type: 'select', label: t('admin.config.fields.defaultPriority'), required: true, staticOptions: optionsFrom(priorityItems, loc) },
          { key: 'routingUnit', type: 'select', label: t('admin.config.fields.routingUnit'), required: true, staticOptions: optionsFrom(asArray(organization.data?.content.units), loc, 'name') },
          { key: 'active', type: 'checkbox', label: t('admin.config.fields.activeCategory'), required: false },
        ]}
        columns={[
          { key: 'code', header: t('admin.config.fields.code'), render: (i) => <span className="mono">{String(i.code)}</span> },
          { key: 'label', header: t('admin.config.fields.label'), render: (i) => loc(i.label as Localized) },
          { key: 'type', header: t('admin.config.fields.complaintType'), render: (i) => String(i.complaintType ?? '') },
          { key: 'active', header: t('common.status'), render: (i) => <Badge tone={i.active === false ? 'neutral' : 'success'}>{i.active === false ? t('common.inactive') : t('common.active')}</Badge> },
        ]}
        renderExtra={(draft, setDraft) => (
          <div className="stack-lg">
            <RecordListEditor
              id={`subcats-${String(draft.code ?? 'new')}`}
              title={t('admin.config.fields.subcategories')}
              itemName={t('admin.config.items.subcategory')}
              items={asArray(draft.subcategories)}
              onChange={(next) => setDraft({ ...draft, subcategories: next })}
              readOnly={readOnly}
              fields={[f.code(), f.localized('label', t('admin.config.fields.label')), { key: 'requiresExplanation', type: 'checkbox', label: t('admin.config.fields.requiresExplanation'), required: false }]}
              columns={[
                { key: 'code', header: t('admin.config.fields.code'), render: (i) => <span className="mono">{String(i.code)}</span> },
                { key: 'label', header: t('admin.config.fields.label'), render: (i) => loc(i.label as Localized) },
              ]}
            />
            <RecordListEditor
              id={`fields-${String(draft.code ?? 'new')}`}
              title={t('admin.config.fields.formFields')}
              itemName={t('admin.config.items.field')}
              keyField="key"
              items={asArray(draft.fields)}
              onChange={(next) => setDraft({ ...draft, fields: next })}
              readOnly={readOnly}
              newItem={() => ({ type: 'text', required: false, audience: 'all' })}
              fields={[
                { key: 'key', type: 'text', label: t('admin.config.fields.fieldKey'), required: true, maxLength: 64, pattern: '^[a-z][A-Za-z0-9]*$' },
                { key: 'type', type: 'select', label: t('admin.config.fields.fieldType'), required: true, staticOptions: fieldTypes },
                f.localized('label', t('admin.config.fields.label')),
                { key: 'required', type: 'checkbox', label: t('admin.config.fields.required'), required: false },
                { key: 'minLength', type: 'number', label: t('admin.config.fields.minLength'), required: false, min: 0, max: 10000 },
                { key: 'maxLength', type: 'number', label: t('admin.config.fields.maxLength'), required: false, min: 1, max: 10000 },
                { key: 'options.list', type: 'select', label: t('admin.config.fields.optionsList'), required: false, staticOptions: listOptions },
              ]}
              columns={[
                { key: 'key', header: t('admin.config.fields.fieldKey'), render: (i) => <span className="mono">{String(i.key)}</span> },
                { key: 'label', header: t('admin.config.fields.label'), render: (i) => loc(i.label as Localized) },
                { key: 'type', header: t('admin.config.fields.fieldType'), render: (i) => String(i.type) },
                { key: 'required', header: t('admin.config.fields.required'), render: (i) => (i.required ? t('common.yes') : t('common.no')) },
              ]}
            />
          </div>
        )}
      />
    </div>
  );
}

// ---------------------------------------------------------------- Roles
export function RolesEditor({ content, onChange, readOnly }: SectionEditorProps) {
  const { t } = useTranslation();
  const f = useCommonFields();
  const loc = useLoc();
  const scopes: Option[] = (['tenant', 'unit', 'assigned', 'own'] as const).map((v) => ({ value: v, label: t(`admin.config.scopes.${v}`) }));
  return (
    <RecordListEditor
      id="roles"
      title={t('admin.config.sections.roles')}
      itemName={t('admin.config.items.role')}
      items={asArray(content.roles)}
      onChange={(next) => onChange({ ...content, roles: next })}
      readOnly={readOnly}
      newItem={() => ({ scope: 'assigned' })}
      fields={[f.code(), f.localized('name', t('admin.config.fields.name')), f.localized('description', t('admin.config.fields.description'), false, 500), { key: 'scope', type: 'select', label: t('admin.config.fields.scope'), required: true, staticOptions: scopes }]}
      columns={[
        { key: 'code', header: t('admin.config.fields.code'), render: (i) => <span className="mono">{String(i.code)}</span> },
        { key: 'name', header: t('admin.config.fields.name'), render: (i) => loc(i.name as Localized) },
        { key: 'scope', header: t('admin.config.fields.scope'), render: (i) => t(`admin.config.scopes.${String(i.scope)}`, { defaultValue: String(i.scope) }) },
      ]}
    />
  );
}

// ---------------------------------------------------------------- Permission matrix
export function PermissionsEditor({ versionId, content, onChange, readOnly }: SectionEditorProps) {
  const { t } = useTranslation();
  const loc = useLoc();
  const roles = useSectionContent(versionId, 'roles');
  const { language } = useLocale();
  const catalog = useQuery({ queryKey: ['permission-catalog', language], queryFn: () => api.get<PermissionCatalogEntry[]>('/admin/configuration/permission-catalog'), staleTime: 600_000 });
  const assignments = (content.assignments as Record<string, string[]> | undefined) ?? {};
  const roleList = asArray(roles.data?.content.roles);
  const permissions = (catalog.data ?? []).filter((p) => !p.code.startsWith('platform.'));
  const modules = Array.from(new Set(permissions.map((p) => p.module)));
  const moduleLabel = (module: string) => permissions.find((p) => p.module === module)?.moduleLabel ?? module;

  if (roles.isPending || catalog.isPending) return <LoadingState rows={4} />;

  const toggle = (role: string, permission: string, checked: boolean) => {
    const current = assignments[role] ?? [];
    const next = checked ? [...current, permission] : current.filter((p) => p !== permission);
    onChange({ ...content, assignments: { ...assignments, [role]: next } });
  };

  return (
    <div className="stack">
      <p className="text-small text-muted">{t('admin.config.permissionsIntro')}</p>
      <div className="matrix-wrap">
        <table className="matrix">
          <caption className="visually-hidden">{t('admin.config.sections.permissions')}</caption>
          <thead>
            <tr>
              <th scope="col">{t('admin.config.sections.permissions')}</th>
              {roleList.map((r) => (
                <th key={String(r.code)} scope="col">
                  <span className="stack-sm" style={{ gap: 0 }}>
                    <span>{loc(r.name as Localized)}</span>
                    <span className="text-xs text-muted">{t('admin.config.permissionCount', { count: (assignments[String(r.code)] ?? []).length })}</span>
                  </span>
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {modules.map((module) => (
              <Fragment key={module}>
                <tr className="matrix__module">
                  <th colSpan={roleList.length + 1} scope="colgroup">{moduleLabel(module)}</th>
                </tr>
                {permissions
                  .filter((p) => p.module === module)
                  .map((p) => (
                    <tr key={p.code}>
                      <th scope="row">
                        <span className="stack-sm" style={{ gap: 0 }}>
                          <span>{p.label}</span>
                          <span className="text-xs text-muted mono">{p.code}</span>
                        </span>
                      </th>
                      {roleList.map((r) => {
                        const role = String(r.code);
                        const checked = (assignments[role] ?? []).includes(p.code);
                        return (
                          <td key={role}>
                            <input type="checkbox" checked={checked} disabled={readOnly} onChange={(e) => toggle(role, p.code, e.target.checked)} aria-label={`${loc(r.name as Localized)}: ${p.label}`} />
                          </td>
                        );
                      })}
                    </tr>
                  ))}
              </Fragment>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- SLA
export function SlaEditor({ versionId, content, onChange, readOnly }: SectionEditorProps) {
  const { t } = useTranslation();
  const f = useCommonFields();
  const loc = useLoc();
  const roles = useSectionContent(versionId, 'roles');
  const roleOptions = optionsFrom(asArray(roles.data?.content.roles), loc, 'name');
  return (
    <div className="stack-lg">
      <Card title={t('admin.config.slaGeneral')} headingLevel={3}>
        <RecordForm record={content} onChange={onChange} readOnly={readOnly} idPrefix="sla-general-" fields={[{ key: 'progressUpdateIntervalDays', type: 'number', label: t('admin.config.fields.progressUpdateIntervalDays'), required: false, min: 1, max: 365 }]} />
      </Card>
      <RecordListEditor
        id="sla-rules"
        title={t('admin.config.sections.sla-rules')}
        itemName={t('admin.config.items.slaRule')}
        items={asArray(content.rules)}
        onChange={(next) => onChange({ ...content, rules: next })}
        readOnly={readOnly}
        newItem={() => ({ warningPercent: 75, extension: { allowed: false, maxDays: 0 } })}
        fields={[
          f.code(),
          f.localized('name', t('admin.config.fields.name')),
          { key: 'targetWorkingDays', type: 'number', label: t('admin.config.fields.targetWorkingDays'), required: true, min: 1, max: 365 },
          { key: 'warningPercent', type: 'number', label: t('admin.config.fields.warningPercent'), required: true, min: 1, max: 100 },
          { key: 'escalateToRole', type: 'select', label: t('admin.config.fields.escalateToRole'), required: false, staticOptions: roleOptions },
          { key: 'extension.allowed', type: 'checkbox', label: t('admin.config.fields.extensionAllowed'), required: false },
          { key: 'extension.maxDays', type: 'number', label: t('admin.config.fields.extensionMaxDays'), required: false, min: 0, max: 365 },
        ]}
        columns={[
          { key: 'code', header: t('admin.config.fields.code'), render: (i) => <span className="mono">{String(i.code)}</span> },
          { key: 'name', header: t('admin.config.fields.name'), render: (i) => loc(i.name as Localized) },
          { key: 'days', header: t('admin.config.fields.targetWorkingDays'), render: (i) => String(i.targetWorkingDays ?? '') },
          { key: 'warn', header: t('admin.config.fields.warningPercent'), render: (i) => `${String(i.warningPercent ?? '')}%` },
        ]}
      />
    </div>
  );
}

// ---------------------------------------------------------------- Calendar
export function CalendarEditor({ content, onChange, readOnly }: SectionEditorProps) {
  const { t } = useTranslation();
  const f = useCommonFields();
  const loc = useLoc();
  const fmtDays: Option[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'].map((d) => ({ value: d, label: t(`admin.config.days.${d}`) }));
  return (
    <div className="stack-lg">
      <Card title={t('admin.config.sections.calendars')} headingLevel={3}>
        <RecordForm
          record={content}
          onChange={onChange}
          readOnly={readOnly}
          idPrefix="calendar-"
          fields={[
            { key: 'workingDays', type: 'multiselect', label: t('admin.config.fields.workingDays'), required: true, staticOptions: fmtDays, validation: { minItems: 1 } },
            { key: 'workingHours.start', type: 'time', label: t('admin.config.fields.workStart'), required: true },
            { key: 'workingHours.end', type: 'time', label: t('admin.config.fields.workEnd'), required: true },
          ]}
        />
      </Card>
      <RecordListEditor
        id="holidays"
        title={t('admin.config.holidaysTitle')}
        itemName={t('admin.config.items.holiday')}
        keyField="date"
        items={asArray(content.holidays)}
        onChange={(next) => onChange({ ...content, holidays: [...next].sort((a, b) => String(a.date).localeCompare(String(b.date))) })}
        readOnly={readOnly}
        fields={[{ key: 'date', type: 'date', label: t('admin.config.fields.holidayDate'), required: true }, f.localized('name', t('admin.config.fields.holidayName'))]}
        columns={[
          { key: 'date', header: t('admin.config.fields.holidayDate'), render: (i) => <span className="mono">{String(i.date)}</span> },
          { key: 'name', header: t('admin.config.fields.holidayName'), render: (i) => loc(i.name as Localized) },
        ]}
      />
    </div>
  );
}

// ---------------------------------------------------------------- Workflow viewer (read-only)
export function WorkflowViewer({ content }: SectionEditorProps) {
  const { t } = useTranslation();
  const loc = useLoc();
  const workflows = asArray(content.workflows);
  const [selected, setSelected] = useState<string | null>(workflows[0] ? String(workflows[0].code) : null);
  const wf = workflows.find((w) => w.code === selected);
  const stages = asArray(wf?.stages);
  const transitions = asArray(wf?.transitions);
  const stageName = (code: string) => (code === '$previous' ? '↩' : loc(stages.find((s) => s.code === code)?.name as Localized) || code);

  return (
    <div className="stack-lg">
      <p className="text-small text-muted">{t('admin.config.workflowNote')}</p>
      <label className="field" style={{ maxInlineSize: '28rem' }}>
        <span className="field__label">{t('admin.config.workflowSelect')}</span>
        <NativeSelect options={workflows.map((w) => ({ value: String(w.code), label: loc(w.name as Localized) || String(w.code) }))} value={selected} onChange={setSelected} />
      </label>
      {wf && (
        <ol className="flow" aria-label={t('admin.config.stages')}>
          {stages.map((stage, idx) => {
            const outgoing = transitions.filter((tr) => Array.isArray(tr.from) && (tr.from as string[]).includes(String(stage.code)));
            return (
              <li key={String(stage.code)} className="flow__stage">
                <span className={`flow__dot${stage.final ? ' flow__dot--final' : ''}`} aria-hidden="true">{idx + 1}</span>
                <div className="card card__body stack-sm">
                  <div className="spread">
                    <strong>{loc(stage.name as Localized)}</strong>
                    <span className="cluster">
                      <Badge>{String(stage.status)}</Badge>
                      {!!stage.final && <Badge tone="success">{t('admin.config.finalStage')}</Badge>}
                    </span>
                  </div>
                  {!stage.final && (
                    <span className="text-small text-muted">
                      {t('admin.config.stageResponsible', { role: String(stage.responsibleRole ?? '—') })}
                      {stage.sla ? ` · ${t('admin.config.stageSla', { sla: String(stage.sla) })}` : ''}
                    </span>
                  )}
                  {outgoing.length > 0 && (
                    <ul className="flow__transitions" aria-label={t('admin.config.transitions')}>
                      {outgoing.map((tr) => (
                        <li key={String(tr.code)} className="stack-sm" style={{ gap: 0 }}>
                          <span>
                            <strong>{loc(tr.label as Localized)}</strong> → {stageName(String(tr.to))}
                          </span>
                          <span className="text-xs text-muted">
                            {t('admin.config.transitionRoles', { roles: (tr.roles as string[] | undefined)?.join(', ') ?? '—' })}
                            {tr.confirm ? ` · ${t('admin.config.requiresConfirmationShort')}` : ''}
                            {tr.notify ? ` · ${t('admin.config.notifies', { event: String(tr.notify) })}` : ''}
                            {tr.condition ? ` · ${t('admin.config.condition')}` : ''}
                            {tr.checklist ? ` · ${t('admin.config.checklistShort', { code: String(tr.checklist) })}` : ''}
                          </span>
                        </li>
                      ))}
                    </ul>
                  )}
                </div>
              </li>
            );
          })}
        </ol>
      )}
    </div>
  );
}

export const SECTION_EDITORS: Record<string, (props: SectionEditorProps) => React.JSX.Element> = {
  branding: BrandingEditor,
  organization: OrganizationEditor,
  'reference-data': ReferenceDataEditor,
  'complaint-categories': CategoriesEditor,
  roles: RolesEditor,
  permissions: PermissionsEditor,
  'sla-rules': SlaEditor,
  calendars: CalendarEditor,
  workflows: WorkflowViewer,
};

/** Sections that can never be edited through these screens (viewer only). */
export const READ_ONLY_SECTIONS = new Set(['workflows']);
