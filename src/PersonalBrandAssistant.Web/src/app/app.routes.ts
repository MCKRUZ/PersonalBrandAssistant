import { Routes } from '@angular/router';
import { LayoutComponent } from './shell/layout/layout.component';

export const routes: Routes = [
  {
    path: '',
    component: LayoutComponent,
    children: [
      { path: '', redirectTo: 'feed', pathMatch: 'full' },
      { path: 'feed', loadChildren: () => import('./features/news/news.routes').then(m => m.NEWS_ROUTES) },
      { path: 'discover', loadComponent: () => import('./features/discover/discover.component').then(m => m.DiscoverComponent) },
      { path: 'ideas', loadChildren: () => import('./features/ideas/ideas.routes').then(m => m.IDEAS_ROUTES) },
      { path: 'content', loadChildren: () => import('./features/content/content.routes').then(m => m.CONTENT_ROUTES) },
      { path: 'calendar', loadComponent: () => import('./features/calendar/calendar.component').then(m => m.CalendarComponent) },
      { path: 'analytics', loadComponent: () => import('./features/analytics/analytics.component').then(m => m.AnalyticsComponent) },
      { path: 'listening', loadComponent: () => import('./features/listening/listening.component').then(m => m.ListeningComponent) },
      { path: 'settings', loadChildren: () => import('./features/settings/settings.routes').then(m => m.SETTINGS_ROUTES) },
      { path: 'daily-brief', loadChildren: () => import('./features/digest/digest.routes').then(m => m.digestRoutes) },
      { path: 'format-predictor', loadChildren: () => import('./features/format-predictor/format-predictor.routes').then(m => m.FORMAT_PREDICTOR_ROUTES) },
    ]
  }
];
