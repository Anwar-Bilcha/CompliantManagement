import { apiFetch, buildHeaders, buildUrl, getApiContext, NetworkError, ApiError, type QueryParams } from './client';
import type { ApiProblem } from './contracts';

export interface TransferProgress {
  loaded: number;
  total: number | null;
}

function filenameFromDisposition(header: string | null, fallback: string): string {
  if (!header) return fallback;
  const utf8 = /filename\*=UTF-8''([^;]+)/i.exec(header);
  if (utf8) {
    try {
      return decodeURIComponent(utf8[1].replace(/"/g, ''));
    } catch {
      /* ignore */
    }
  }
  const plain = /filename="?([^";]+)"?/i.exec(header);
  return plain ? plain[1] : fallback;
}

/** Fetches a protected file as a Blob, reporting progress while streaming. */
export async function fetchBlob(
  path: string,
  query: QueryParams | undefined,
  onProgress?: (p: TransferProgress) => void,
  signal?: AbortSignal,
): Promise<{ blob: Blob; fileName: string }> {
  const response = await apiFetch(path, { query, signal, headers: { Accept: '*/*' } });
  const totalHeader = response.headers.get('Content-Length');
  const total = totalHeader ? Number(totalHeader) : null;
  const fileName = filenameFromDisposition(response.headers.get('Content-Disposition'), 'download');
  if (!response.body || !onProgress) {
    return { blob: await response.blob(), fileName };
  }
  const reader = response.body.getReader();
  const chunks: BlobPart[] = [];
  let loaded = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    if (value) {
      chunks.push(value as BlobPart);
      loaded += value.byteLength;
      onProgress({ loaded, total });
    }
  }
  const type = response.headers.get('Content-Type') ?? 'application/octet-stream';
  return { blob: new Blob(chunks, { type }), fileName };
}

export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.rel = 'noopener';
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  setTimeout(() => URL.revokeObjectURL(url), 30_000);
}

export async function downloadFile(path: string, query?: QueryParams, onProgress?: (p: TransferProgress) => void): Promise<void> {
  const { blob, fileName } = await fetchBlob(path, query, onProgress);
  saveBlob(blob, fileName);
}

/**
 * Downloads a file returned by a POST (the public tracking page proves access with the reference number and tracking
 * code in the body, so the secret never appears in a URL).
 */
export async function downloadPostedFile(path: string, body: unknown, fallbackName = 'document.pdf'): Promise<void> {
  const response = await apiFetch(path, { method: 'POST', body, auth: false, headers: { Accept: '*/*' } });
  const fileName = filenameFromDisposition(response.headers.get('Content-Disposition'), fallbackName);
  saveBlob(await response.blob(), fileName);
}

/** Opens a protected file inline in a new tab (evidence preview) without exposing the token in a URL. */
export async function openBlobInNewTab(path: string, query?: QueryParams): Promise<void> {
  const preview = window.open('', '_blank');
  const { blob } = await fetchBlob(path, query);
  const url = URL.createObjectURL(blob);
  if (preview) preview.location.href = url;
  else window.location.assign(url);
  setTimeout(() => URL.revokeObjectURL(url), 120_000);
}

/** Multipart upload with progress events (XHR is the only browser API that reports upload progress). */
export function uploadWithProgress<T>(
  path: string,
  formData: FormData,
  options: { headers?: Record<string, string>; onProgress?: (p: TransferProgress) => void; auth?: boolean } = {},
): Promise<T> {
  return new Promise<T>((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    xhr.open('POST', buildUrl(path));
    const headers = buildHeaders({ headers: options.headers, auth: options.auth });
    headers.forEach((value, key) => xhr.setRequestHeader(key, value));
    xhr.upload.onprogress = (event) => {
      options.onProgress?.({ loaded: event.loaded, total: event.lengthComputable ? event.total : null });
    };
    xhr.onerror = () => reject(new NetworkError(navigator.onLine === false ? 'offline' : 'network', navigator.onLine === false));
    xhr.onload = () => {
      const isJson = (xhr.getResponseHeader('Content-Type') ?? '').includes('json');
      const payload = isJson && xhr.responseText ? JSON.parse(xhr.responseText) : undefined;
      if (xhr.status >= 200 && xhr.status < 300) {
        resolve(payload as T);
        return;
      }
      if (xhr.status === 401 && options.auth !== false) getApiContext().onSessionExpired?.();
      const problem: ApiProblem = { title: xhr.statusText || 'Upload failed', status: xhr.status, ...(payload ?? {}) };
      reject(new ApiError(problem));
    };
    xhr.send(formData);
  });
}
