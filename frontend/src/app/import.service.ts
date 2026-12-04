import { HttpClient, HttpEvent } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export type ImportStatus = 'Pending' | 'Processing' | 'Completed' | 'PartiallyCompleted' | 'Failed';
export type ImportErrorType = 'Validation' | 'Duplicate';

export interface ImportJob {
  id: string;
  fileName: string;
  fileSize: number;
  status: ImportStatus;
  uploadedAt: string;
  startedAt: string | null;
  finishedAt: string | null;
  totalRows: number;
  processedRows: number;
  successRows: number;
  errorRows: number;
  duplicateRows: number;
  failureReason: string | null;
  summary: { progressPercent: number; successRate: number; durationSeconds: number | null; rowsPerSecond: number | null };
}

export interface ImportError {
  rowNumber: number;
  errorType: ImportErrorType;
  message: string;
  rawData: string;
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export const STATUS_LABELS: Record<ImportStatus, string> = {
  Pending: 'Bekliyor',
  Processing: 'İşleniyor',
  Completed: 'Tamamlandı',
  PartiallyCompleted: 'Kısmen Tamamlandı',
  Failed: 'Başarısız',
};

export const isActive = (j: ImportJob) => j.status === 'Pending' || j.status === 'Processing';

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 ** 2) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 ** 2).toFixed(1)} MB`;
}

@Injectable({ providedIn: 'root' })
export class ImportService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/imports';

  upload(file: File): Observable<HttpEvent<ImportJob>> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<ImportJob>(this.base, form, { reportProgress: true, observe: 'events' });
  }

  list(page: number, pageSize = 20) {
    return this.http.get<Paged<ImportJob>>(this.base, { params: { page, pageSize } });
  }

  get(id: string) {
    return this.http.get<ImportJob>(`${this.base}/${id}`);
  }

  errors(id: string, page: number, type: ImportErrorType | '' = '', pageSize = 50) {
    const params: Record<string, string | number> = { page, pageSize };
    if (type) params['type'] = type;
    return this.http.get<Paged<ImportError>>(`${this.base}/${id}/errors`, { params });
  }

  exportUrl(id: string, type: ImportErrorType | '' = '') {
    return `${this.base}/${id}/errors/export${type ? `?type=${type}` : ''}`;
  }
}
