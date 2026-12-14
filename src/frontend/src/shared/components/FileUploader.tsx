import { useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { CircleCheck, CircleX, FileText, Trash, Upload } from 'lucide-react';
import type { Option, UploadPolicy } from '../../core/api/contracts';
import { Button } from '../../design-system/components/Button';
import { NativeSelect, TextInput } from '../../design-system/components/forms/controls';
import { ProgressBar } from '../../design-system/components/Feedback';
import { useFormatters } from '../../core/localization/format';

export interface UploadItem {
  id: string;
  file: File;
  evidenceType: string | null;
  description: string;
  status: 'pending' | 'uploading' | 'done' | 'error';
  progress: number;
  error?: string;
}

export interface FileUploaderProps {
  items: UploadItem[];
  onItemsChange: (items: UploadItem[]) => void;
  policy: UploadPolicy;
  evidenceTypes: Option[];
  disabled?: boolean;
  /** Allow choosing several files at once (default true). */
  multiple?: boolean;
  showDescription?: boolean;
  /** Error shown for the whole uploader (e.g. a missing required attachment). */
  error?: string | null;
  label?: string;
}

function extensionOf(name: string): string {
  const idx = name.lastIndexOf('.');
  return idx >= 0 ? name.slice(idx).toLowerCase() : '';
}

/**
 * Controlled file uploader (spec §12.4): allowed types, maximum size and count are enforced before
 * upload; progress and status are shown per file. The backend validates real file content.
 */
export function FileUploader({ items, onItemsChange, policy, evidenceTypes, disabled, multiple = true, showDescription = false, error, label }: FileUploaderProps) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const inputId = useId();
  const inputRef = useRef<HTMLInputElement>(null);
  const [dragging, setDragging] = useState(false);
  const [rejections, setRejections] = useState<string[]>([]);
  const allowed = policy.allowedExtensions.map((e) => e.toLowerCase());

  const addFiles = (files: FileList | File[]) => {
    const rejected: string[] = [];
    const next = [...items];
    for (const file of Array.from(files)) {
      if (next.length >= policy.maxFiles) {
        rejected.push(`${file.name}: ${t('validation.tooManyFiles', { max: policy.maxFiles })}`);
        continue;
      }
      if (allowed.length && !allowed.includes(extensionOf(file.name))) {
        rejected.push(`${file.name}: ${t('validation.invalidFile')}`);
        continue;
      }
      if (file.size > policy.maxFileSizeMb * 1024 * 1024) {
        rejected.push(`${file.name}: ${t('validation.fileTooLarge', { max: policy.maxFileSizeMb })}`);
        continue;
      }
      next.push({
        id: `${file.name}-${file.size}-${file.lastModified}-${Math.random().toString(36).slice(2, 7)}`,
        file,
        evidenceType: evidenceTypes.length === 1 ? evidenceTypes[0].value : null,
        description: '',
        status: 'pending',
        progress: 0,
      });
    }
    setRejections(rejected);
    onItemsChange(next);
  };

  const update = (id: string, patch: Partial<UploadItem>) => onItemsChange(items.map((i) => (i.id === id ? { ...i, ...patch } : i)));

  return (
    <div className="stack">
      <div
        className={`dropzone${dragging ? ' dropzone--active' : ''}`}
        onDragOver={(e) => {
          e.preventDefault();
          if (!disabled) setDragging(true);
        }}
        onDragLeave={() => setDragging(false)}
        onDrop={(e) => {
          e.preventDefault();
          setDragging(false);
          if (!disabled) addFiles(e.dataTransfer.files);
        }}
      >
        <Upload size={28} aria-hidden="true" />
        <p>
          {t('evidence.dropHere')}{' '}
          <Button variant="link" onClick={() => inputRef.current?.click()} disabled={disabled} aria-describedby={`${inputId}-hint`}>
            {multiple ? t('evidence.choose') : t('evidence.chooseOne')}
          </Button>
        </p>
        <p id={`${inputId}-hint`} className="text-muted text-small">
          {t('evidence.allowed', { types: allowed.join(', '), size: policy.maxFileSizeMb })}
        </p>
        <input
          ref={inputRef}
          id={inputId}
          type="file"
          className="visually-hidden"
          multiple={multiple}
          accept={allowed.join(',')}
          aria-label={label ?? t('evidence.file')}
          disabled={disabled}
          tabIndex={-1}
          onChange={(e) => {
            if (e.target.files) addFiles(e.target.files);
            e.target.value = '';
          }}
        />
      </div>
      {(error || rejections.length > 0) && (
        <div className="field__error" role="alert">
          <CircleX size={16} aria-hidden="true" />
          <span className="stack-sm">
            {error && <span>{error}</span>}
            {rejections.map((r) => (
              <span key={r}>{r}</span>
            ))}
          </span>
        </div>
      )}
      {items.length > 0 && (
        <ul className="file-list">
          {items.map((item) => (
            <li key={item.id} className="file-item">
              <FileText size={22} aria-hidden="true" />
              <div className="stack-sm" style={{ minInlineSize: 0 }}>
                <span className="file-item__name">{item.file.name}</span>
                <span className="file-item__meta">
                  {fmt.fileSize(item.file.size)} ·{' '}
                  {item.status === 'pending' && t('evidence.ready')}
                  {item.status === 'uploading' && t('evidence.uploading', { percent: Math.round(item.progress) })}
                  {item.status === 'done' && (
                    <span className="cluster" style={{ display: 'inline-flex', color: 'var(--tone-success-fg)' }}>
                      <CircleCheck size={14} aria-hidden="true" /> {t('evidence.done')}
                    </span>
                  )}
                  {item.status === 'error' && <span style={{ color: 'var(--tone-danger-fg)' }}>{t('evidence.failed')}: {item.error}</span>}
                </span>
                {item.status === 'uploading' && <ProgressBar value={item.progress} label={item.file.name} />}
                {item.status !== 'done' && (
                  <div className="grid-2">
                    <label className="field">
                      <span className="field__label">
                        {t('evidence.type')}
                        <span className="field__required" aria-hidden="true">*</span>
                      </span>
                      <NativeSelect
                        options={evidenceTypes}
                        value={item.evidenceType}
                        onChange={(v) => update(item.id, { evidenceType: v })}
                        disabled={disabled || item.status === 'uploading'}
                        aria-required
                        aria-invalid={!item.evidenceType && item.status === 'error' ? true : undefined}
                      />
                    </label>
                    {showDescription && (
                      <label className="field">
                        <span className="field__label">{t('evidence.description')}</span>
                        <TextInput value={item.description} maxLength={500} onChange={(e) => update(item.id, { description: e.target.value })} disabled={disabled || item.status === 'uploading'} />
                      </label>
                    )}
                  </div>
                )}
              </div>
              {item.status !== 'uploading' && item.status !== 'done' && (
                <Button
                  variant="ghost"
                  iconOnly
                  disabled={disabled}
                  onClick={() => onItemsChange(items.filter((i) => i.id !== item.id))}
                  aria-label={t('common.removeItem', { name: item.file.name })}
                  icon={<Trash size={18} aria-hidden="true" />}
                />
              )}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
