import { Routes } from '@angular/router';
import { APP_NAME } from './app.branding';
import { authGuard, guestGuard } from './core/guards/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./features/auth/login.component').then((m) => m.LoginComponent),
    canActivate: [guestGuard],
  },
  {
    path: 'about',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'about' },
    title: `${APP_NAME} | About`,
  },
  {
    path: 'privacy',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'privacy' },
    title: `${APP_NAME} | Privacy Policy`,
  },
  {
    path: 'terms',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'terms' },
    title: `${APP_NAME} | Terms of Service`,
  },
  {
    path: 'share/:token',
    loadComponent: () =>
      import('./features/share/public-board-view/public-board-view.component').then(
        (m) => m.PublicBoardViewComponent,
      ),
    data: { embed: false },
    title: `${APP_NAME} | Shared Board`,
  },
  {
    path: 'embed/:token',
    loadComponent: () =>
      import('./features/share/public-board-view/public-board-view.component').then(
        (m) => m.PublicBoardViewComponent,
      ),
    data: { embed: true },
    title: `${APP_NAME} | Embedded Board`,
  },
  {
    path: 'oauth/authorize',
    loadComponent: () =>
      import('./features/oauth-consent/oauth-consent/oauth-consent.component').then(
        (m) => m.OAuthConsentComponent,
      ),
    canActivate: [authGuard],
  },
  {
    path: 'board/:id',
    loadComponent: () =>
      import('./features/board/board-view/board-view.component').then((m) => m.BoardViewComponent),
    canActivate: [authGuard],
  },
  {
    path: '',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/shell/app-shell/app-shell.component').then((m) => m.AppShellComponent),
    children: [
      {
        path: 'dashboard',
        loadComponent: () =>
          import('./features/dashboard/dashboard/dashboard.component').then(
            (m) => m.DashboardComponent,
          ),
      },
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'dashboard',
      },
    ],
  },
  {
    path: '**',
    redirectTo: 'dashboard',
  },
];
