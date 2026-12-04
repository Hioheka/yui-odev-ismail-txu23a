import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse, HttpEventType } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { interval } from 'rxjs';
import { ImportJob, ImportService, STATUS_LABELS, formatBytes, isActive } from './import.service';

const MAX_SIZE = 200 * 1024 * 1024;

@Component({
  selector: 'app-imports-page',
  imports: [RouterLink, DatePipe, DecimalPipe],
  template: `
    <section class="card">
      <h2>CSV Dosyası Yükle</h2>
      <p class="muted">
        Başlık satırı: <code>Customer ID, First Name, Last Name, National ID, Email, Phone, Birth Date, Created Date</code>
        · En fazla 200 MB
      </p>
      <div class="upload-row">
        <input type="file" accept=".csv,text/csv" aria-label="CSV dosyası" (change)="pick($event)" [disabled]="uploading()" />
        <button (click)="upload()" [disabled]="!file() || uploading()">Yükle</button>
      </div>
      @if (uploading()) {
        <div class="progress" role="progressbar" [attr.aria-valuenow]="uploadPercent()"><div [style.width.%]="uploadPercent()"></div></div>
        <p class="muted">Yükleniyor… %{{ uploadPercent() }}</p>
      }
      @if (message(); as m) {
        <p [class]="m.ok ? 'ok' : 'error'" role="status">{{ m.text }}</p>
      }
    </section>

    <section class="card">
      <div class="title-row">
        <h2>Yükleme Geçmişi</h2>
        <button class="secondary" (click)="load()">Yenile</button>
      </div>
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Dosya</th><th>Yüklenme</th><th>Durum</th><th>İlerleme</th>
              <th class="num">Toplam</th><th class="num">Başarılı</th><th class="num">Hatalı</th><th class="num">Mükerrer</th>
            </tr>
          </thead>
          <tbody>
            @for (j of jobs(); track j.id) {
              <tr>
                <td><a [routerLink]="['/imports', j.id]">{{ j.fileName }}</a><div class="muted small">{{ size(j.fileSize) }}</div></td>
                <td>{{ j.uploadedAt | date: 'dd.MM.yyyy HH:mm:ss' }}</td>
                <td><span class="badge" [class]="'badge ' + j.status">{{ labels[j.status] }}</span></td>
                <td class="progress-cell">
                  <div class="progress"><div [style.width.%]="j.summary.progressPercent"></div></div>
                  <span class="small">%{{ j.summary.progressPercent }}</span>
                </td>
                <td class="num">{{ j.totalRows | number }}</td>
                <td class="num">{{ j.successRows | number }}</td>
                <td class="num">{{ j.errorRows | number }}</td>
                <td class="num">{{ j.duplicateRows | number }}</td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="muted">Henüz dosya yüklenmedi.</td></tr>
            }
          </tbody>
        </table>
      </div>
      <div class="pager">
        <button class="secondary" (click)="go(-1)" [disabled]="page() === 1">‹ Önceki</button>
        <span>Sayfa {{ page() }} / {{ pages() }}</span>
        <button class="secondary" (click)="go(1)" [disabled]="page() >= pages()">Sonraki ›</button>
      </div>
    </section>
  `,
})
export class ImportsPage {
  private readonly api = inject(ImportService);
  protected readonly labels = STATUS_LABELS;
  protected readonly size = formatBytes;

  protected readonly jobs = signal<ImportJob[]>([]);
  protected readonly page = signal(1);
  protected readonly total = signal(0);
  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.total() / 20)));
  protected readonly file = signal<File | null>(null);
  protected readonly uploading = signal(false);
  protected readonly uploadPercent = signal(0);
  protected readonly message = signal<{ ok: boolean; text: string } | null>(null);

  constructor() {
    this.load();
    // Poll only while something is still running.
    interval(2000).pipe(takeUntilDestroyed()).subscribe(() => {
      if (this.jobs().some(isActive)) this.load();
    });
  }

  load() {
    this.api.list(this.page()).subscribe((r) => {
      this.jobs.set(r.items);
      this.total.set(r.totalCount);
    });
  }

  go(delta: number) {
    this.page.update((p) => p + delta);
    this.load();
  }

  pick(event: Event) {
    const f = (event.target as HTMLInputElement).files?.[0] ?? null;
    this.message.set(null);
    if (f && !f.name.toLowerCase().endsWith('.csv')) {
      this.message.set({ ok: false, text: 'Sadece .csv uzantılı dosyalar kabul edilir.' });
      this.file.set(null);
    } else if (f && f.size > MAX_SIZE) {
      this.message.set({ ok: false, text: 'Dosya 200 MB sınırını aşıyor.' });
      this.file.set(null);
    } else {
      this.file.set(f);
    }
  }

  upload() {
    const f = this.file();
    if (!f) return;
    this.uploading.set(true);
    this.uploadPercent.set(0);
    this.api.upload(f).subscribe({
      next: (e) => {
        if (e.type === HttpEventType.UploadProgress && e.total) this.uploadPercent.set(Math.round((100 * e.loaded) / e.total));
        if (e.type === HttpEventType.Response) {
          this.message.set({ ok: true, text: `"${f.name}" kuyruğa alındı. İşlem no: ${e.body?.id}` });
          this.page.set(1);
          this.load();
        }
      },
      error: (err: HttpErrorResponse) => {
        this.uploading.set(false);
        this.message.set({ ok: false, text: err.error?.detail ?? 'Yükleme başarısız oldu.' });
      },
      complete: () => this.uploading.set(false),
    });
  }
}
