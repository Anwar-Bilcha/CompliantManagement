import { useState } from 'react';
import { RouterProvider } from 'react-router';
import { AppProviders, createQueryClient } from './providers/AppProviders';
import { createAppRouter } from './router/routes';
import { ErrorBoundary } from '../core/error-handling/ErrorBoundary';
import { UpdatePrompt } from '../pwa/UpdatePrompt';

export function App() {
  const [client] = useState(createQueryClient);
  const [router] = useState(createAppRouter);
  return (
    <ErrorBoundary>
      <AppProviders client={client}>
        <RouterProvider router={router} />
        <UpdatePrompt />
      </AppProviders>
    </ErrorBoundary>
  );
}
