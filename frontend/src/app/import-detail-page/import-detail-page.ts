import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';
import { interval } from 'rxjs';
import { ImportError, ImportErrorType, ImportJob, ImportService, STATUS_LABELS, isActive } from '../import.service';

@Component({
  selector: 'app-import-detail-page',
  imports: [
    RouterLink, DatePipe, DecimalPipe, MatButtonModule, MatButtonToggleModule, MatCardModule,
    MatProgressBarModule, MatTableModule,
  ],
  templateUrl: './import-detail-page.html',
  styleUrl: './import-detail-page.scss',
})
export class ImportDetailPage {
  api = inject(ImportService);

  id = input.required<string>(); // from the :id route param
  labels = STATUS_LABELS;
  columns = ['rowNumber', 'errorType', 'message', 'rawData'];

  job = signal<ImportJob | null>(null);
  notFound = signal(false);
  errors = signal<ImportError[]>([]);
  errorTotal = signal(0);
  page = signal(1);
  type = signal<ImportErrorType | ''>('');
  pageCount = computed(() => Math.max(1, Math.ceil(this.errorTotal() / 50)));

  constructor() {
    queueMicrotask(() => this.load());
    interval(2000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => {
        const job = this.job();
        if (job && isActive(job)) this.load();
      });
  }

  load() {
    this.api.get(this.id()).subscribe({
      next: (job) => {
        this.job.set(job);
        this.loadErrors();
      },
      error: () => this.notFound.set(true),
    });
  }

  loadErrors() {
    this.api.errors(this.id(), this.page(), this.type()).subscribe((res) => {
      this.errors.set(res.items);
      this.errorTotal.set(res.totalCount);
    });
  }

  setType(type: ImportErrorType | '') {
    this.type.set(type);
    this.page.set(1);
    this.loadErrors();
  }

  changePage(diff: number) {
    this.page.update((p) => p + diff);
    this.loadErrors();
  }
}
