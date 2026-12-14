import { useState } from 'react';
import { describe, expect, it, afterEach, vi } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { FormBuilder } from './FormBuilder';
import type { UiFieldDefinition } from '../../validation/engine';
import { mockFetch, renderWithProviders } from '../../../test/utils';

const fields: UiFieldDefinition[] = [
  { key: 'region', type: 'select', label: 'Region', required: true, options: { list: 'region' } },
  { key: 'woreda', type: 'select', label: 'Woreda', required: true, options: { list: 'woreda', dependsOn: 'region' } },
  { key: 'otherExplanation', type: 'textarea', label: 'Explain', required: true, visibleWhen: { field: 'fields.region', op: 'eq', value: 'OTHER' } },
];

function Harness({ onValues }: { onValues: (v: Record<string, unknown>) => void }) {
  const [values, setValues] = useState<Record<string, unknown>>({});
  return (
    <FormBuilder
      fields={fields}
      values={values}
      scope={{ fields: values }}
      onChange={(key, value) =>
        setValues((prev) => {
          const next = { ...prev, [key]: value };
          onValues(next);
          return next;
        })
      }
    />
  );
}

const page = (items: { value: string; label: string; parent?: string }[]) => ({ items, page: 1, pageSize: 200, totalCount: items.length, totalPages: 1 });

describe('FormBuilder dependent selects', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('loads child options for the selected parent and clears the child when the parent changes', async () => {
    const fetchMock = mockFetch((url) => {
      if (url.pathname === '/api/v1/lookups/region') return page([{ value: 'HR', label: 'Harari' }, { value: 'OTHER', label: 'Other region' }]);
      if (url.pathname === '/api/v1/lookups/woreda') {
        return url.searchParams.get('parent') === 'HR' ? page([{ value: 'ABADIR', label: 'Abadir', parent: 'HR' }, { value: 'ERER', label: 'Erer', parent: 'HR' }]) : page([]);
      }
      return undefined;
    });
    const onValues = vi.fn();
    const user = userEvent.setup();
    renderWithProviders(<Harness onValues={onValues} />);

    const region = await screen.findByLabelText(/Region/);
    await waitFor(() => expect(region).not.toBeDisabled());
    // The child is disabled until a parent is chosen.
    expect(screen.getByLabelText(/Woreda/)).toBeDisabled();

    await user.selectOptions(region, 'HR');
    const woreda = screen.getByLabelText(/Woreda/);
    await waitFor(() => expect(woreda).not.toBeDisabled());
    await user.selectOptions(woreda, 'ABADIR');
    expect(onValues).toHaveBeenLastCalledWith({ region: 'HR', woreda: 'ABADIR' });

    // Parent changes → dependent value is cleared and the conditional field appears.
    await user.selectOptions(region, 'OTHER');
    expect(onValues).toHaveBeenLastCalledWith({ region: 'OTHER', woreda: null });
    expect(await screen.findByLabelText(/Explain/)).toBeInTheDocument();
    const woredaCall = fetchMock.mock.calls.find(([u]) => String(u).includes('/lookups/woreda') && String(u).includes('parent=HR'));
    expect(woredaCall).toBeTruthy();
  });

  it('never offers free text for categorical fields', async () => {
    mockFetch((url) => (url.pathname === '/api/v1/lookups/region' ? page([{ value: 'HR', label: 'Harari' }]) : undefined));
    renderWithProviders(<Harness onValues={() => {}} />);
    const region = await screen.findByLabelText(/Region/);
    expect(region.tagName).toBe('SELECT');
  });
});
