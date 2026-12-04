import { Routes } from '@angular/router';
import { ImportsPage } from './imports-page';

export const routes: Routes = [
  { path: '', component: ImportsPage },
  { path: '**', redirectTo: '' },
];
