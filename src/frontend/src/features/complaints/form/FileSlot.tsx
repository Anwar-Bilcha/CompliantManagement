import { useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { FileText, Paperclip, Trash } from 'lucide-react';
import type { UploadPolicy } from '../../../core/api/contracts';
import { describeError } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { Button } from '../../../design-system/components/Button';
import { ProgressBar } from '../../../design-system/components/Feedback';
import { extensionOf, stageFile, type StagedFile } from './staging';

export interface FileSlotProps {
  id: string;
  label: string;
  help?: string | null;
  required: boolean;
  error?: string | null;
  files: StagedFile[];
  onChange: (files: StagedFile[]) => void;
  /** How many files this slot takes (1 unless the slot accepts several). */
  maxFiles: number;
  policy: UploadPolicy;
  mode: 'public' | 'staff';
  /** The earlier case whose document fills this slot automatically. */
  autoAttachedFrom?: string | null;
  disabled?: boolean;
  /** Reports whether an upload is in progress (submission waits for it). */
  onBusyChange?: (busy: boolean) => void;
}

/**
 * One named document slot of an application (e.g. "Detailed written petition"). Files are uploaded as soon as they are
 * chosen, checked by the server against the institution's limits, and attached when the application is submitted.
 */
export function FileSlot({ id, label, help, required, error, files, onChange, maxFiles, policy, mode, autoAttachedFrom, disabled, onBusyChange }: FileSlotProps) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const inputRef = useRef<HTMLInputElement>(null);
  const hintId = useId();
  const [uploading, setUploading] = useState<{ name: string; percent: number } | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const allowed = policy.allowedExtensions.map((e) => e.toLowerCase());
  const full = files.length >= maxFiles;

  const add = async (chosen: FileList | null) => {
    const file = chosen?.[0];
    if (!file) return;
    setProblem(null);
    if (allowed.length && !allowed.includes(extensionOf(file.name))) {
      setProblem(`${file.name}: ${t('validation.invalidFile')}`);
      return;
    }
    if (file.size > policy.maxFileSizeMb * 1024 * 1024) {
      setProblem(`${file.name}: ${t('validation.fileTooLarge', { max: policy.maxFileSizeMb })}`);
      return;
    }
    setUploading({ name: file.name, percent: 0 });
    onBusyChange?.(true);
    try {
      const staged = await stageFile(file, mode, (p) => setUploading({ name: file.name, percent: p.total ? Math.round((p.loaded / p.total) * 100) : 50 }));
      onChange([...files, { token: staged.token, fileName: staged.fileName, sizeBytes: staged.sizeBytes }]);
    } catch (err) {
      setProblem(`${file.name}: ${describeError(err, t)}`);
    } finally {
      setUploading(null);
      onBusyChange?.(false);
    }
  };

  const describedBy = [hintId, error || problem ? `${id}-error` : null].filter(Boolean).join(' ');
  return (
    <div className="field" id={`${id}-group`} role="group" aria-labelledby={`${id}-label`} aria-describedby={describedBy}>
      <span id={`${id}-label`} className="field__label">
        {label}
        {required && !autoAttachedFrom && <span className="field__required" aria-hidden="true">*</span>}
      </span>
      {help && <span className="field__help">{help}</span>}
      {autoAttachedFrom && <span className="field__help">{t('apply.autoAttached', { reference: autoAttachedFrom })}</span>}
      {files.length > 0 && (
        <ul className="file-list">
          {files.map((f) => (
            <li key={f.token} className="file-item">
              <FileText size={20} aria-hidden="true" />
              <div className="stack-sm" style={{ minInlineSize: 0 }}>
                <span className="file-item__name">{f.fileName}</span>
                <span className="file-item__meta">{fmt.fileSize(f.sizeBytes)}</span>
              </div>
              <Button variant="ghost" iconOnly disabled={disabled} onClick={() => onChange(files.filter((x) => x.token !== f.token))}
                aria-label={t('apply.fileSlot.remove', { name: f.fileName })} icon={<Trash size={18} aria-hidden="true" />} />
            </li>
          ))}
        </ul>
      )}
      {uploading && <ProgressBar value={uploading.percent} label={t('apply.fileSlot.uploading', { name: uploading.name, percent: uploading.percent })} />}
      {!full && (
        <div>
          <Button id={id} variant="secondary" size="sm" icon={<Paperclip size={16} aria-hidden="true" />} disabled={disabled || !!uploading}
            onClick={() => inputRef.current?.click()} aria-invalid={error ? true : undefined}>
            {files.length ? t('apply.fileSlot.chooseMore') : t('apply.fileSlot.choose')}
          </Button>
          <input ref={inputRef} type="file" className="visually-hidden" tabIndex={-1} accept={allowed.join(',')} aria-label={label}
            onChange={(e) => { void add(e.target.files); e.target.value = ''; }} />
        </div>
      )}
      <span id={hintId} className="text-muted text-small">
        {t('apply.fileSlot.limit', { count: maxFiles, size: policy.maxFileSizeMb, types: allowed.join(', ') })}
      </span>
      {(error || problem) && (
        <span id={`${id}-error`} className="field__error" role="alert">
          {problem ?? error}
        </span>
      )}
    </div>
  );
}
