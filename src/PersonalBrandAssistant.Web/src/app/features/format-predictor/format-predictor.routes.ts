import { Routes } from '@angular/router';

export const FORMAT_PREDICTOR_ROUTES: Routes = [
  {
    path: 'label-check',
    loadComponent: () => import('./label-check/label-check.component').then(m => m.LabelCheckComponent),
  },
  {
    path: 'results',
    loadComponent: () => import('./results/results.component').then(m => m.FormatPredictorResultsComponent),
  },
];
