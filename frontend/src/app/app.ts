import { Component } from '@angular/core';
import { RouterLink, RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink],
  template: `
    <header>
      <a routerLink="/" class="brand"><h1>Müşteri Veri Aktarımı</h1></a>
      <a href="/swagger" target="_blank" rel="noopener" class="muted small">API dokümantasyonu</a>
    </header>
    <main><router-outlet /></main>
  `,
})
export class App {}
