import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ToastService } from '../toast.service';
import { ImportsPage } from './imports-page';

describe('ImportsPage', () => {
  beforeEach(() =>
    TestBed.configureTestingModule({
      imports: [ImportsPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }),
  );

  it('should list uploaded files', async () => {
    const fixture = TestBed.createComponent(ImportsPage);
    const job = { id: '1', fileName: 'customers.csv', status: 'PartiallyCompleted', uploadedAt: '2026-12-04T10:00:00Z',
      totalRows: 10, successRows: 8, errorRows: 1, duplicateRows: 1 };
    TestBed.inject(HttpTestingController)
      .expectOne('/api/imports?page=1&pageSize=20')
      .flush({ items: [job], page: 1, pageSize: 20, totalCount: 1 });
    await fixture.whenStable();

    const text = (fixture.nativeElement as HTMLElement).textContent;
    expect(text).toContain('customers.csv');
    expect(text).toContain('Partially Completed');
  });

  it('should show error toast with reason when a running job fails', () => {
    const fixture = TestBed.createComponent(ImportsPage);
    const http = TestBed.inject(HttpTestingController);
    const toast = TestBed.inject(ToastService);
    vi.spyOn(toast, 'error');
    const job = { id: '1', fileName: 'a.csv', status: 'Processing', failureReason: null };

    http.expectOne('/api/imports?page=1&pageSize=20').flush({ items: [job], page: 1, pageSize: 20, totalCount: 1 });
    fixture.componentInstance.load();
    http.expectOne('/api/imports?page=1&pageSize=20').flush({
      items: [{ ...job, status: 'Failed', failureReason: 'File contains no data rows' }],
      page: 1, pageSize: 20, totalCount: 1,
    });

    expect(toast.error).toHaveBeenCalledWith('a.csv failed: File contains no data rows');
  });
});
