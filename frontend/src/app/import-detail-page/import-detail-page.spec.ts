import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ImportDetailPage } from './import-detail-page';

const job = {
  id: 'abc', fileName: 'customers.csv', status: 'PartiallyCompleted', uploadedAt: '2026-12-04T10:00:00Z',
  totalRows: 10, processedRows: 10, successRows: 8, errorRows: 1, duplicateRows: 1, failureReason: null,
  summary: { progressPercent: 100, successRate: 80, durationSeconds: 1, rowsPerSecond: 10 },
};

describe('ImportDetailPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [ImportDetailPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  it('should show job and its errors', async () => {
    const fixture = TestBed.createComponent(ImportDetailPage);
    fixture.componentRef.setInput('id', 'abc');
    await Promise.resolve();
    http.expectOne('/api/imports/abc').flush(job);
    http.expectOne('/api/imports/abc/errors?page=1&pageSize=50').flush({
      items: [{ rowNumber: 5, errorType: 'Validation', message: 'Email format is invalid', rawData: 'C1,Ali' }],
      page: 1, pageSize: 50, totalCount: 1,
    });
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('customers.csv');
    expect(el.textContent).toContain('Email format is invalid');
    expect(el.querySelector('a[download]')?.getAttribute('href')).toBe('/api/imports/abc/errors/export');
  });

  it('should show not found for unknown id', async () => {
    const fixture = TestBed.createComponent(ImportDetailPage);
    fixture.componentRef.setInput('id', 'x');
    await Promise.resolve();
    http.expectOne('/api/imports/x').flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Import not found.');
    http.verify();
  });
});
