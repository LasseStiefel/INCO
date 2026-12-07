import React from 'react';
import ReactDOM from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { App } from './App';
import { isWorkflowDataWindow, WorkflowDataWindow } from './NodeRunData';
import '@xyflow/react/dist/style.css';
import './index.css';
import './styles.css';
const client = new QueryClient({
  defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } },
});
ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <QueryClientProvider client={client}>
      {isWorkflowDataWindow() ? <WorkflowDataWindow /> : <App />}
    </QueryClientProvider>
  </React.StrictMode>,
);
