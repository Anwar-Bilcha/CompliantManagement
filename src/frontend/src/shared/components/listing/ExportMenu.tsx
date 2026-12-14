import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Download, FileSpreadsheet, FileText } from 'lucide-react';
import { Button } from '../../../design-system/components/Button';
import { Menu } from '../../../design-system/components/Menu';
import { downloadFile } from '../../../core/api/transfer';
import type { QueryParams } from '../../../core/api/client';
import { useToast } from '../../../core/notifications/ToastProvider';
import { describeError } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';

/**
 * PDF / XLSX export. "All" exports the complete filtered and sorted result set server-side;
 * "current page" exports only the visible page (spec §7.6).
 */
export function ExportMenu({ endpoint, params, disabled }: { endpoint: string; params: QueryParams; disabled?: boolean }) {
  const { t } = useTranslation();
  const toast = useToast();
  const fmt = useFormatters();
  const [busy, setBusy] = useState(false);
  const [loaded, setLoaded] = useState(0);

  const run = async (format: 'pdf' | 'xlsx', scope: 'all' | 'page') => {
    setBusy(true);
    setLoaded(0);
    try {
      const query: QueryParams = { ...params, format, scope };
      if (scope === 'all') delete query.page;
      await downloadFile(endpoint, query, (p) => setLoaded(p.loaded));
      toast.success(t('export.done'));
    } catch (err) {
      toast.error(`${t('export.failed')} ${describeError(err, t)}`);
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <Menu
        label={t('export.export')}
        trigger={(props) => (
          <Button {...props} variant="secondary" icon={<Download size={18} aria-hidden="true" />} loading={busy} disabled={disabled || busy}>
            {t('export.export')}
          </Button>
        )}
        items={[
          { key: 'pdf-all', label: t('export.pdfAll'), icon: <FileText size={18} aria-hidden="true" />, onSelect: () => void run('pdf', 'all') },
          { key: 'xlsx-all', label: t('export.xlsxAll'), icon: <FileSpreadsheet size={18} aria-hidden="true" />, onSelect: () => void run('xlsx', 'all') },
          { key: 'pdf-page', label: t('export.pdfPage'), icon: <FileText size={18} aria-hidden="true" />, onSelect: () => void run('pdf', 'page'), separatorBefore: true },
          { key: 'xlsx-page', label: t('export.xlsxPage'), icon: <FileSpreadsheet size={18} aria-hidden="true" />, onSelect: () => void run('xlsx', 'page') },
        ]}
      />
      {busy && (
        <span className="listing-toolbar__status" role="status" aria-live="polite">
          {loaded > 0 ? t('export.progress', { size: fmt.fileSize(loaded) }) : t('export.inProgress')}
        </span>
      )}
    </>
  );
}
