import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { interval } from 'rxjs';
import { ImportError, ImportErrorType, ImportJob, ImportService, STATUS_LABELS, formatBytes, isActive } from './import.service';

@Component({
  selector: 'app-import-detail-page',
  imports: [RouterLink, DatePipe, DecimalPipe],
  template: `
    <a routerLink="/" class="back">‹ Yükleme geçmişi</a>
    @if (job(); as j) {
      <section class="card">
        <div class="title-row">
          <h2>{{ j.fileName }}</h2>
          <span [class]="'badge ' + j.status">{{ labels[j.status] }}</span>
        </div>
        <p class="muted small">İşlem no: <code>{{ j.id }}</code> · {{ size(j.fileSize) }}</p>
        <div class="progress big"><div [style.width.%]="j.summary.progressPercent"></div></div>
        <p class="small">{{ j.processedRows | number }} / {{ j.totalRows | number }} satır işlendi (%{{ j.summary.progressPercent }})</p>
        @if (j.failureReason) {
          <p class="error">{{ j.failureReason }}</p>
        }

        <div class="stats">
          <div class="stat"><span>Toplam</span><strong>{{ j.totalRows | number }}</strong></div>
          <div class="stat ok"><span>Başarılı</span><strong>{{ j.successRows | number }}</strong></div>
          <div class="stat bad"><span>Hatalı</span><strong>{{ j.errorRows | number }}</strong></div>
          <div class="stat warn"><span>Mükerrer</span><strong>{{ j.duplicateRows | number }}</strong></div>
          <div class="stat"><span>Başarı oranı</span><strong>%{{ j.summary.successRate }}</strong></div>
          <div class="stat"><span>Süre</span><strong>{{ j.summary.durationSeconds ?? '-' }} sn</strong></div>
        </div>

        <dl class="times">
          <dt>Yüklenme</dt><dd>{{ j.uploadedAt | date: 'dd.MM.yyyy HH:mm:ss' }}</dd>
          <dt>Başlangıç</dt><dd>{{ (j.startedAt | date: 'dd.MM.yyyy HH:mm:ss') ?? '-' }}</dd>
          <dt>Bitiş</dt><dd>{{ (j.finishedAt | date: 'dd.MM.yyyy HH:mm:ss') ?? '-' }}</dd>
          <dt>Hız</dt><dd>{{ j.summary.rowsPerSecond ? (j.summary.rowsPerSecond | number) + ' satır/sn' : '-' }}</dd>
        </dl>
      </section>

      <section class="card">
        <div class="title-row">
          <h2>Hata Raporu</h2>
          <div class="actions">
            <select [value]="type()" (change)="setType($any($event.target).value)" aria-label="Hata tipi">
              <option value="">Tümü</option>
              <option value="Validation">Doğrulama</option>
              <option value="Duplicate">Mükerrer</option>
            </select>
            <a class="button" [href]="api.exportUrl(id(), type())" download>CSV olarak indir</a>
          </div>
        </div>
        <div class="table-wrap">
          <table>
            <thead><tr><th class="num">Satır</th><th>Tip</th><th>Hata nedeni</th><th>Ham veri</th></tr></thead>
            <tbody>
              @for (e of errors(); track e.rowNumber + e.errorType) {
                <tr>
                  <td class="num">{{ e.rowNumber }}</td>
                  <td><span [class]="'badge ' + (e.errorType === 'Duplicate' ? 'PartiallyCompleted' : 'Failed')">{{ e.errorType === 'Duplicate' ? 'Mükerrer' : 'Doğrulama' }}</span></td>
                  <td>{{ e.message }}</td>
                  <td><code class="raw">{{ e.rawData }}</code></td>
                </tr>
              } @empty {
                <tr><td colspan="4" class="muted">Hatalı kayıt yok.</td></tr>
              }
            </tbody>
          </table>
        </div>
        <div class="pager">
          <button class="secondary" (click)="go(-1)" [disabled]="page() === 1">‹ Önceki</button>
          <span>Sayfa {{ page() }} / {{ pages() }} · {{ errorTotal() | number }} kayıt</span>
          <button class="secondary" (click)="go(1)" [disabled]="page() >= pages()">Sonraki ›</button>
        </div>
      </section>
    } @else if (notFound()) {
      <p class="error">İşlem bulunamadı.</p>
    }
  `,
})
export class ImportDetailPage {
  protected readonly api = inject(ImportService);
  protected readonly labels = STATUS_LABELS;
  protected readonly size = formatBytes;

  readonly id = input.required<string>(); // bound from the :id route param
  protected readonly job = signal<ImportJob | null>(null);
  protected readonly notFound = signal(false);
  protected readonly errors = signal<ImportError[]>([]);
  protected readonly errorTotal = signal(0);
  protected readonly page = signal(1);
  protected readonly type = signal<ImportErrorType | ''>('');
  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.errorTotal() / 50)));

  constructor() {
    queueMicrotask(() => this.refresh());
    interval(2000).pipe(takeUntilDestroyed()).subscribe(() => {
      const j = this.job();
      if (j && isActive(j)) this.refresh();
    });
  }

  refresh() {
    this.api.get(this.id()).subscribe({
      next: (j) => this.job.set(j),
      error: () => this.notFound.set(true),
    });
    this.loadErrors();
  }

  loadErrors() {
    this.api.errors(this.id(), this.page(), this.type()).subscribe((r) => {
      this.errors.set(r.items);
      this.errorTotal.set(r.totalCount);
    });
  }

  setType(t: ImportErrorType | '') {
    this.type.set(t);
    this.page.set(1);
    this.loadErrors();
  }

  go(delta: number) {
    this.page.update((p) => p + delta);
    this.loadErrors();
  }
}
