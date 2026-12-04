import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from './app';
import { formatBytes, ImportService } from './import.service';

describe('App', () => {
  beforeEach(() => TestBed.configureTestingModule({ imports: [App], providers: [provideRouter([])] }));

  it('renders the header', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).querySelector('h1')?.textContent).toContain('Müşteri Veri Aktarımı');
  });
});

describe('ImportService', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] }));

  it('requests filtered error pages and builds export urls', () => {
    const api = TestBed.inject(ImportService);
    const http = TestBed.inject(HttpTestingController);
    api.errors('abc', 2, 'Duplicate').subscribe();
    http.expectOne('/api/imports/abc/errors?page=2&pageSize=50&type=Duplicate').flush({ items: [], page: 2, pageSize: 50, totalCount: 0 });
    expect(api.exportUrl('abc', 'Validation')).toBe('/api/imports/abc/errors/export?type=Validation');
    http.verify();
  });

  it('formats byte sizes', () => {
    expect(formatBytes(512)).toBe('512 B');
    expect(formatBytes(2048)).toBe('2.0 KB');
    expect(formatBytes(5 * 1024 * 1024)).toBe('5.0 MB');
  });
});
