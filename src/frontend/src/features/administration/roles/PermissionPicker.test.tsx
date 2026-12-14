import { useState } from 'react';
import { describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { PermissionGroup } from '../../../core/api/contracts';
import { groupState, PermissionPicker, toggleGroup, togglePermission } from './PermissionPicker';

const groups: PermissionGroup[] = [
  {
    module: { code: 'administration', label: 'አስተዳደር' },
    permissions: [
      { code: 'admin.users', label: 'ተጠቃሚዎችን ማስተዳደር', description: null },
      { code: 'admin.roles', label: 'ሚናዎችን ማስተዳደር', description: 'ሚናዎችን መፍጠርና ፈቃዶቻቸውን መምረጥ።' },
    ],
  },
  {
    module: { code: 'reporting', label: 'ሪፖርቶች' },
    permissions: [
      { code: 'reports.view', label: 'ሪፖርቶችን ማየት', description: null },
      { code: 'reports.export', label: 'ሪፖርቶችን ማውረድ', description: null },
      { code: 'reports.schedule', label: 'ሪፖርቶችን ማቀድ', description: null },
    ],
  },
];

describe('permission selection helpers', () => {
  it('reports whether all, some or none of a module is selected', () => {
    expect(groupState(groups[1], [])).toBe('none');
    expect(groupState(groups[1], ['reports.view'])).toBe('some');
    expect(groupState(groups[1], ['reports.view', 'reports.export', 'reports.schedule'])).toBe('all');
  });

  it('selects or clears a whole module without touching other modules', () => {
    expect(toggleGroup(groups[1], ['admin.users', 'reports.view'], true)).toEqual(['admin.users', 'reports.view', 'reports.export', 'reports.schedule']);
    expect(toggleGroup(groups[1], ['admin.users', 'reports.view', 'reports.export'], false)).toEqual(['admin.users']);
    expect(togglePermission('admin.roles', ['admin.users'], true)).toEqual(['admin.users', 'admin.roles']);
    expect(togglePermission('admin.users', ['admin.users'], false)).toEqual([]);
  });
});

function Harness({ initial = [] as string[] }) {
  const [value, setValue] = useState<string[]>(initial);
  return (
    <>
      <PermissionPicker groups={groups} value={value} onChange={setValue} />
      <output data-testid="value">{value.join(',')}</output>
    </>
  );
}

describe('PermissionPicker', () => {
  it('groups permissions by module with the labels it is given', () => {
    render(<Harness />);
    expect(screen.getByRole('group', { name: 'አስተዳደር' })).toBeInTheDocument();
    expect(screen.getByRole('group', { name: 'ሪፖርቶች' })).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: /ሚናዎችን ማስተዳደር/ })).toBeInTheDocument();
    expect(screen.getByText('ሚናዎችን መፍጠርና ፈቃዶቻቸውን መምረጥ።')).toBeInTheDocument();
  });

  it('"select all" ticks every permission of its module and shows the partly selected state', async () => {
    const user = userEvent.setup();
    render(<Harness initial={['reports.view']} />);
    // One "select all" per module, named after the module for screen readers.
    const reportsAll = screen.getByRole('checkbox', { name: 'Select all permissions in ሪፖርቶች' }) as HTMLInputElement;
    expect(reportsAll.id).toBe('perm-reporting-all');
    expect(reportsAll.indeterminate).toBe(true);
    expect(reportsAll.checked).toBe(false);

    await user.click(reportsAll);
    expect(screen.getByTestId('value').textContent).toBe('reports.view,reports.export,reports.schedule');
    expect(reportsAll.checked).toBe(true);
    expect(reportsAll.indeterminate).toBe(false);

    await user.click(reportsAll);
    expect(screen.getByTestId('value').textContent).toBe('');

    await user.click(screen.getByRole('checkbox', { name: /ተጠቃሚዎችን ማስተዳደር/ }));
    expect(screen.getByTestId('value').textContent).toBe('admin.users');
    expect((document.getElementById('perm-administration-all') as HTMLInputElement).indeterminate).toBe(true);
  });
});
