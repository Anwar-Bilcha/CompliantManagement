import { describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import { StatusBadge, PriorityBadge } from './Badge';

describe('StatusBadge', () => {
  it('always shows the text label with the configured tone and an icon (never colour only)', () => {
    const { container } = render(<StatusBadge status={{ code: 'closed', label: 'Closed', tone: 'success', icon: 'check-circle' }} />);
    expect(screen.getByText('Closed')).toBeInTheDocument();
    const badge = container.querySelector('.badge');
    expect(badge).toHaveClass('badge--success');
    expect(badge?.querySelector('svg')).not.toBeNull();
  });

  it('falls back to a neutral icon for unknown icon names', () => {
    const { container } = render(<StatusBadge status={{ code: 'x', label: 'Custom', tone: 'accent', icon: 'does-not-exist' }} />);
    expect(container.querySelector('svg')).not.toBeNull();
    expect(container.querySelector('.badge')).toHaveClass('badge--accent');
  });

  it('renders nothing without a status', () => {
    const { container } = render(<StatusBadge status={null} />);
    expect(container).toBeEmptyDOMElement();
  });

  it('renders priority labels', () => {
    render(<PriorityBadge priority={{ code: 'urgent', label: 'Urgent', tone: 'danger', rank: 4 }} />);
    expect(screen.getByText('Urgent')).toBeInTheDocument();
  });
});
