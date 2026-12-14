import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './design-system/index.css';
import './core/localization/i18n';
import { App } from './app/App';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
