import { Component, type ErrorInfo, type ReactNode } from 'react';
import { ErrorState } from '../../design-system/patterns/States';
import i18n from '../localization/i18n';

interface State { hasError: boolean }

/** Last-resort boundary: never shows stack traces or sensitive details to users (spec §17). */
export class ErrorBoundary extends Component<{ children: ReactNode }, State> {
  state: State = { hasError: false };

  static getDerivedStateFromError(): State {
    return { hasError: true };
  }

  componentDidCatch(error: Error, info: ErrorInfo): void {
    if (import.meta.env.DEV) console.error(error, info.componentStack);
  }

  render() {
    if (this.state.hasError) {
      return (
        <div className="full-page-state">
          <ErrorState
            title={i18n.t('errors.unexpected')}
            message={i18n.t('errors.unexpectedMessage')}
            onRetry={() => window.location.reload()}
          />
        </div>
      );
    }
    return this.props.children;
  }
}
