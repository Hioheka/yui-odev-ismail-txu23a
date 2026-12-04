import { Routes } from '@angular/router';
import { ImportDetailPage } from './import-detail-page/import-detail-page';
import { ImportsPage } from './imports-page/imports-page';

export const routes: Routes = [
  { path: '', component: ImportsPage },
  { path: 'imports/:id', component: ImportDetailPage },
  { path: '**', redirectTo: '' },
];
