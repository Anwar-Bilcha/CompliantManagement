import { uploadWithProgress, type TransferProgress } from '../../../core/api/transfer';
import type { StagedUpload } from '../../../core/api/contracts';

/** A file uploaded before the application is submitted, kept as a token the submission refers to. */
export interface StagedFile {
  token: string;
  fileName: string;
  sizeBytes: number;
}

/**
 * Uploads one file to the staging area: public applicants without an account, staff with their session. The server
 * checks the type, size and content; the application claims the token when it is submitted (so it never exists without
 * its documents), and unused files expire.
 */
export function stageFile(file: File, mode: 'public' | 'staff', onProgress?: (p: TransferProgress) => void): Promise<StagedUpload> {
  const form = new FormData();
  form.append('file', file);
  return uploadWithProgress<StagedUpload>(mode === 'public' ? '/public/uploads' : '/complaints/uploads', form, { onProgress, auth: mode === 'staff' });
}

export function extensionOf(name: string): string {
  const idx = name.lastIndexOf('.');
  return idx >= 0 ? name.slice(idx).toLowerCase() : '';
}
