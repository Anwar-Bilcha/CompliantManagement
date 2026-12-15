import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Download, Eye, Plus, Stamp } from 'lucide-react';
import { api } from '../../core/api/client';
import { downloadFile, openBlobInNewTab, uploadWithProgress } from '../../core/api/transfer';
import type { ComplaintFormDefinition, EvidenceItem } from '../../core/api/contracts';
import { describeError } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { useToast } from '../../core/notifications/ToastProvider';
import { Button } from '../../design-system/components/Button';
import { Dialog } from '../../design-system/components/Dialog';
import { EmptyState, ErrorState, LoadingState } from '../../design-system/patterns/States';
import { FileUploader, type UploadItem } from '../../shared/components/FileUploader';
import { uploadSequentially } from '../../shared/utilities/uploads';

const PREVIEWABLE = ['application/pdf', 'image/png', 'image/jpeg'];

/** Evidence list with audited, authorized viewing and controlled upload (SRS §7.6, spec §12.4). */
export function EvidencePanel({ complaintId, canView, canUpload }: { complaintId: string; canView: boolean; canUpload: boolean }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const queryClient = useQueryClient();
  const [uploadOpen, setUploadOpen] = useState(false);
  const [items, setItems] = useState<UploadItem[]>([]);
  const [busy, setBusy] = useState(false);

  const list = useQuery({ queryKey: ['evidence', complaintId], queryFn: () => api.get<EvidenceItem[]>(`/complaints/${complaintId}/evidence`), enabled: canView });
  const form = useQuery({ queryKey: ['complaint-form', 'staff'], queryFn: () => api.get<ComplaintFormDefinition>('/complaints/form'), enabled: canUpload && uploadOpen, staleTime: 300_000 });

  if (!canView) return <EmptyState title={t('evidence.noPermission')} />;

  const upload = async () => {
    if (items.some((i) => !i.evidenceType && i.status !== 'done')) {
      toast.error(`${t('evidence.type')}: ${t('validation.requiredSelect')}`);
      return;
    }
    setBusy(true);
    const result = await uploadSequentially(
      items,
      (updater) => setItems((prev) => updater(prev)),
      (item, onProgress) => {
        const fd = new FormData();
        fd.append('file', item.file);
        fd.append('evidenceType', item.evidenceType ?? '');
        if (item.description) fd.append('description', item.description);
        return uploadWithProgress<EvidenceItem>(`/complaints/${complaintId}/evidence`, fd, { onProgress });
      },
      (err) => describeError(err, t),
    );
    setBusy(false);
    void queryClient.invalidateQueries({ queryKey: ['evidence', complaintId] });
    void queryClient.invalidateQueries({ queryKey: ['history', complaintId] });
    if (result.succeeded && !result.failed) {
      toast.success(t('evidence.uploaded', { name: items.map((i) => i.file.name).join(', ') }));
      setItems([]);
      setUploadOpen(false);
    }
  };

  const open = async (e: EvidenceItem) => {
    try {
      if (PREVIEWABLE.includes(e.contentType)) await openBlobInNewTab(`/evidence/${e.id}/content`, { disposition: 'inline' });
      else await downloadFile(`/evidence/${e.id}/content`, { disposition: 'attachment' });
    } catch (err) {
      toast.error(describeError(err, t));
    }
  };

  const download = async (e: EvidenceItem) => {
    try {
      await downloadFile(`/evidence/${e.id}/content`, { disposition: 'attachment' });
    } catch (err) {
      toast.error(describeError(err, t));
    }
  };

  return (
    <div className="stack">
      {canUpload && (
        <Button variant="secondary" icon={<Plus size={18} aria-hidden="true" />} onClick={() => setUploadOpen(true)} style={{ alignSelf: 'flex-start' }}>
          {t('evidence.upload')}
        </Button>
      )}
      {list.isPending ? (
        <LoadingState rows={2} />
      ) : list.isError ? (
        <ErrorState message={describeError(list.error, t)} onRetry={() => void list.refetch()} />
      ) : list.data.length === 0 ? (
        <EmptyState title={t('evidence.empty')} />
      ) : (
        <ul className="file-list">
          {list.data.map((e) => (
            <li key={e.id} className="file-item" style={{ gridTemplateColumns: '1fr auto' }}>
              <div className="stack-sm" style={{ minInlineSize: 0, gap: 2 }}>
                <span className="file-item__name">{e.fileName}</span>
                <span className="file-item__meta">
                  {e.evidenceType.label} · {fmt.fileSize(e.sizeBytes)} · {t('evidence.uploadedBy', { name: e.uploadedBy })} · {fmt.dateTime(e.uploadedAt)}
                </span>
                {e.description && <span className="text-small">{e.description}</span>}
                <span className="text-xs text-muted mono" title={e.sha256}>
                  {t('evidence.fingerprint')}: {e.sha256.slice(0, 16)}…
                </span>
              </div>
              <span className="cluster">
                {e.purgedAt ? <span className="text-small text-muted">{t('evidence.purged', { date: fmt.date(e.purgedAt) })}</span> : (
                <>
                <Button size="sm" variant="secondary" icon={<Eye size={16} aria-hidden="true" />} onClick={() => void open(e)} aria-label={`${t('evidence.view')}: ${e.fileName}`}>
                  {t('evidence.view')}
                </Button>
                <Button size="sm" variant="ghost" iconOnly icon={<Download size={16} aria-hidden="true" />} onClick={() => void download(e)} aria-label={`${t('evidence.download')}: ${e.fileName}`} />
                {e.copyAvailable && (
                  <Button size="sm" variant="ghost" iconOnly icon={<Stamp size={16} aria-hidden="true" />} title={t('evidence.copy')}
                    onClick={() => void downloadFile(`/evidence/${e.id}/copy`).catch((err) => toast.error(describeError(err, t)))} aria-label={`${t('evidence.copy')}: ${e.fileName}`} />
                )}
                </>
                )}
              </span>
            </li>
          ))}
        </ul>
      )}
      <Dialog
        open={uploadOpen}
        onClose={() => setUploadOpen(false)}
        busy={busy}
        title={t('evidence.uploadTitle')}
        wide
        footer={
          <>
            <Button variant="secondary" onClick={() => setUploadOpen(false)} disabled={busy}>{t('actions.cancel')}</Button>
            <Button variant="primary" onClick={() => void upload()} loading={busy} disabled={!items.some((i) => i.status !== 'done')}>{t('actions.upload')}</Button>
          </>
        }
      >
        {form.isPending ? <LoadingState rows={2} /> : form.data ? <FileUploader items={items} onItemsChange={setItems} policy={form.data.upload} evidenceTypes={form.data.evidenceTypes} showDescription disabled={busy} /> : <ErrorState onRetry={() => void form.refetch()} />}
      </Dialog>
    </div>
  );
}
