import type { UploadItem } from '../components/FileUploader';
import type { TransferProgress } from '../../core/api/transfer';

/** Uploads pending items one by one, updating per-item progress/status through the state setter. */
export async function uploadSequentially(
  items: UploadItem[],
  setItems: (updater: (prev: UploadItem[]) => UploadItem[]) => void,
  uploadOne: (item: UploadItem, onProgress: (p: TransferProgress) => void) => Promise<unknown>,
  describe: (error: unknown) => string,
): Promise<{ succeeded: number; failed: number }> {
  let succeeded = 0;
  let failed = 0;
  const patch = (id: string, p: Partial<UploadItem>) => setItems((prev) => prev.map((i) => (i.id === id ? { ...i, ...p } : i)));
  for (const item of items) {
    if (item.status === 'done') continue;
    patch(item.id, { status: 'uploading', progress: 0, error: undefined });
    try {
      await uploadOne(item, (p) => patch(item.id, { progress: p.total ? (p.loaded / p.total) * 100 : 50 }));
      patch(item.id, { status: 'done', progress: 100 });
      succeeded++;
    } catch (err) {
      patch(item.id, { status: 'error', error: describe(err) });
      failed++;
    }
  }
  return { succeeded, failed };
}
