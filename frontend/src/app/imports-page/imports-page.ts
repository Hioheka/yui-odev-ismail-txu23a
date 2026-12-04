import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse, HttpEventType } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';
import { interval } from 'rxjs';
import { ImportJob, ImportService, STATUS_LABELS, isActive } from '../import.service';
import { ToastService } from '../toast.service';

@Component({
  selector: 'app-imports-page',
  imports: [RouterLink, DatePipe, DecimalPipe, MatButtonModule, MatCardModule, MatProgressBarModule, MatTableModule],
  templateUrl: './imports-page.html',
  styleUrl: './imports-page.scss',
})
export class ImportsPage {
  private api = inject(ImportService);
  private toast = inject(ToastService);

  labels: Record<string, string> = STATUS_LABELS;
  columns = ['fileName', 'uploadedAt', 'status', 'totalRows', 'successRows', 'errorRows', 'duplicateRows'];

  jobs = signal<ImportJob[]>([]);
  page = signal(1);
  total = signal(0);
  pageCount = computed(() => Math.max(1, Math.ceil(this.total() / 20)));

  file = signal<File | null>(null);
  uploading = signal(false);
  uploadPercent = signal(0);

  constructor() {
    this.load();
    // refresh while a file is being processed
    interval(2000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => {
        if (this.jobs().some(isActive)) this.load();
      });
  }

  load() {
    this.api.list(this.page()).subscribe((res) => {
      this.notifyFinished(res.items);
      this.jobs.set(res.items);
      this.total.set(res.totalCount);
    });
  }

  changePage(diff: number) {
    this.page.update((p) => p + diff);
    this.load();
  }

  onFileChange(event: Event) {
    const file = (event.target as HTMLInputElement).files?.[0] ?? null;
    this.file.set(null);
    if (file && !file.name.toLowerCase().endsWith('.csv')) {
      this.toast.error('Only .csv files can be uploaded.');
      return;
    }
    if (file && file.size > 200 * 1024 * 1024) {
      this.toast.error('File exceeds the 200 MB limit.');
      return;
    }
    this.file.set(file);
  }

  upload() {
    const file = this.file();
    if (!file) return;

    this.uploading.set(true);
    this.uploadPercent.set(0);
    this.api.upload(file).subscribe({
      next: (event) => {
        if (event.type === HttpEventType.UploadProgress && event.total) {
          this.uploadPercent.set(Math.round((event.loaded / event.total) * 100));
        }
        if (event.type === HttpEventType.Response && event.body) {
          this.toast.success(`${file.name} uploaded, processing.`);
          this.file.set(null);
          this.page.set(1);
          // add it as pending so we get a toast even if it finishes before the next refresh
          this.jobs.update((jobs) => [event.body!, ...jobs]);
          this.load();
        }
      },
      error: (err: HttpErrorResponse) => {
        this.uploading.set(false);
        this.toast.error(err.error?.detail ?? 'Upload failed.');
      },
      complete: () => this.uploading.set(false),
    });
  }

  // show a toast for jobs that were running on the previous refresh and are finished now
  private notifyFinished(jobs: ImportJob[]) {
    const running = this.jobs().filter(isActive).map((j) => j.id);
    for (const job of jobs) {
      if (!running.includes(job.id) || isActive(job)) continue;
      if (job.status === 'Failed') {
        this.toast.error(`${job.fileName} failed: ${job.failureReason}`);
      } else {
        this.toast.success(`${job.fileName} completed: ${job.successRows} imported, ${job.errorRows + job.duplicateRows} rejected.`);
      }
    }
  }
}
