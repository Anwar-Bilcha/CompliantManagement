import { useEffect, useId, useRef, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { X } from 'lucide-react';
import { Button, type ButtonVariant } from './Button';

export interface DialogProps {
  open: boolean;
  onClose: () => void;
  title: ReactNode;
  description?: ReactNode;
  children?: ReactNode;
  footer?: ReactNode;
  variant?: 'dialog' | 'drawer' | 'drawer-start';
  wide?: boolean;
  /** Prevent closing (e.g. while a submission is in progress). */
  busy?: boolean;
  role?: 'dialog' | 'alertdialog';
  className?: string;
}

/**
 * Accessible modal built on the native <dialog> element: focus is trapped and restored by the browser,
 * Escape closes it, and the page behind becomes inert (spec §16 "accessible dialogs").
 */
export function Dialog({ open, onClose, title, description, children, footer, variant = 'dialog', wide, busy, role = 'dialog', className }: DialogProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const descId = useId();
  const { t } = useTranslation();

  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    if (open && !el.open) {
      if (typeof el.showModal === 'function') el.showModal();
      else el.setAttribute('open', '');
    } else if (!open && el.open) {
      if (typeof el.close === 'function') el.close();
      else el.removeAttribute('open');
    }
  }, [open]);

  const classes = [
    variant === 'dialog' ? 'dialog' : 'drawer',
    variant === 'drawer-start' && 'drawer--start',
    wide && 'dialog--wide',
    className,
  ]
    .filter(Boolean)
    .join(' ');

  return (
    <dialog
      ref={ref}
      className={classes}
      role={role === 'alertdialog' ? 'alertdialog' : undefined}
      aria-labelledby={titleId}
      aria-describedby={description ? descId : undefined}
      onCancel={(event) => {
        event.preventDefault();
        if (!busy) onClose();
      }}
      onClick={(event) => {
        if (event.target === ref.current && !busy) onClose();
      }}
    >
      {open && (
        <div className="dialog__inner">
          <div className="dialog__header">
            <div className="stack-sm">
              <h2 className="dialog__title" id={titleId}>{title}</h2>
              {description && <div id={descId} className="text-muted">{description}</div>}
            </div>
            <Button variant="ghost" iconOnly onClick={onClose} disabled={busy} aria-label={t('actions.close')} icon={<X size={20} aria-hidden="true" />} />
          </div>
          {children && <div className="dialog__body">{children}</div>}
          {footer && <div className="dialog__footer">{footer}</div>}
        </div>
      )}
    </dialog>
  );
}

export interface ConfirmationDialogProps {
  open: boolean;
  title: ReactNode;
  /** Must clearly explain the consequence of the action (spec §4.4). */
  message: ReactNode;
  confirmLabel?: string;
  cancelLabel?: string;
  tone?: Extract<ButtonVariant, 'primary' | 'danger' | 'success'>;
  busy?: boolean;
  onConfirm: () => void;
  onCancel: () => void;
  children?: ReactNode;
}

export function ConfirmationDialog({ open, title, message, confirmLabel, cancelLabel, tone = 'primary', busy, onConfirm, onCancel, children }: ConfirmationDialogProps) {
  const { t } = useTranslation();
  return (
    <Dialog
      open={open}
      onClose={onCancel}
      title={title}
      busy={busy}
      role="alertdialog"
      footer={
        <>
          <Button variant="secondary" onClick={onCancel} disabled={busy}>
            {cancelLabel ?? t('actions.cancel')}
          </Button>
          <Button variant={tone} onClick={onConfirm} loading={busy}>
            {confirmLabel ?? t('actions.confirm')}
          </Button>
        </>
      }
    >
      <div className="preline">{message}</div>
      {children}
    </Dialog>
  );
}
