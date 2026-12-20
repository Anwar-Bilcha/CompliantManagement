import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, screen, waitFor } from '@testing-library/react';
import type { ComplaintFormDefinition } from '../../core/api/contracts';
import { ToastProvider } from '../../core/notifications/ToastProvider';
import { mockFetch, renderWithProviders } from '../../test/utils';
import { ComplaintForm } from './ComplaintForm';

/** A tier grievance service: instructions to acknowledge, no free-text subject, phone required, named document slots. */
const FORM: ComplaintFormDefinition = {
  complaintTypes: [{
    value: 'tier-1', label: 'Tier 1 – Branch Office grievance', description: 'Grievance against a branch action.', tier: 1,
    instructions: '- Step 1 (Read Instructions): read the eligibility rules.\n- Step 2 (Fill Form): attach the petition.',
    acknowledgeInstructions: true, subjectMode: 'hidden', descriptionMode: 'hidden', contactRule: 'phone',
    identityModes: ['public', 'confidential'], additionalEvidence: false, nameLabel: 'Applicant Full Name', escalatesFrom: [],
  }],
  categories: [{
    value: 'TIER1', label: 'Branch grievance', parent: 'tier-1', description: null, subcategories: [], requiredAttachments: [],
    fields: [
      { key: 'actionDate', type: 'date', label: 'Date of Action / Decision', required: true, group: 'history' },
      { key: 'detailedPetition', type: 'file', label: 'Detailed Written Petition', required: true, group: 'documents', evidenceType: 'detailed-petition', maxFiles: 1 },
    ],
  }],
  commonFields: [{ key: 'age', type: 'number', label: 'Age', required: true, group: 'applicant', min: 1, max: 120 }],
  confidentialityOptions: [{ value: 'public', label: 'Standard' }, { value: 'confidential', label: 'Confidential' }, { value: 'anonymous', label: 'Anonymous' }],
  subject: { minLength: 5, maxLength: 200 },
  description: { minLength: 30, maxLength: 5000 },
  upload: { allowedExtensions: ['.pdf'], maxFileSizeMb: 10, maxFiles: 10 },
  evidenceTypes: [{ value: 'detailed-petition', label: 'Detailed written petition' }],
  intakeChannels: null,
  fieldGroups: [
    { code: 'applicant', label: 'Applicant profile', step: 'about' },
    { code: 'history', label: 'Prior decision details', step: 'details' },
    { code: 'documents', label: 'Supporting file uploads', step: 'attachments' },
  ],
  drafts: true,
};

describe('ComplaintForm for a tier service', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('walks through instructions, profile, history and document slots, and checks the required file', async () => {
    mockFetch((url) => (url.pathname === '/api/v1/public/complaint-form' ? FORM : undefined));
    renderWithProviders(<ToastProvider><ComplaintForm mode="public" onSubmitted={() => undefined} /></ToastProvider>);

    // Service step: choose the tier.
    fireEvent.click(await screen.findByRole('radio', { name: /Tier 1/ }));
    fireEvent.click(screen.getByRole('button', { name: /Next/ }));

    // Instructions: shown as bullets and must be acknowledged.
    expect(await screen.findByText(/Step 1 \(Read Instructions\)/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Next/ }));
    expect(await screen.findAllByText(/Confirm that you have read the instructions/)).not.toHaveLength(0);
    fireEvent.click(screen.getByRole('checkbox', { name: /I have read the instructions/ }));
    fireEvent.click(screen.getByRole('button', { name: /Next/ }));

    // About you: the service's name label, its applicant fields, no anonymous option, phone required.
    expect(await screen.findByLabelText(/Applicant Full Name/)).toBeInTheDocument();
    expect(screen.getByLabelText(/Age/)).toBeInTheDocument();
    expect(screen.queryByRole('radio', { name: /Anonymous/ })).toBeNull();
    fireEvent.change(screen.getByLabelText(/Applicant Full Name/), { target: { value: 'Ahmed Abdullahi Yusuf' } });
    fireEvent.change(screen.getByLabelText(/Age/), { target: { value: '34' } });
    fireEvent.click(screen.getByRole('button', { name: /Next/ }));
    expect(await screen.findAllByText(/This field is required|Enter/)).not.toHaveLength(0);
    fireEvent.change(screen.getByLabelText(/Phone number/), { target: { value: '+251911555666' } });
    fireEvent.click(screen.getByRole('button', { name: /Next/ }));

    // Details: no subject or description (hidden for the service), the prior decision group instead.
    expect(await screen.findByText('Prior decision details')).toBeInTheDocument();
    expect(screen.queryByLabelText(/Short title/)).toBeNull();
    fireEvent.change(screen.getByLabelText(/Date of Action/), { target: { value: '2026-10-15' } });
    fireEvent.click(screen.getByRole('button', { name: /Next/ }));

    // Documents: the required petition slot blocks the next step until a file is attached.
    expect(await screen.findByText('Detailed Written Petition')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Save as draft/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Next/ }));
    await waitFor(() => expect(screen.getAllByText(/This field is required/).length).toBeGreaterThan(0));
    expect(screen.queryByText(/Check your answers|Make sure everything is correct/)).toBeNull();
  });
});
