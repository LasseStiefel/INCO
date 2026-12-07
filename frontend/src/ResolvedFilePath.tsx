import { useDeferredValue } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from './api';

export function ResolvedFilePath({ path, kind }: { path: string; kind?: 'data' | 'pdf' }) {
  const current = useDeferredValue(path);
  const relative = Boolean(path.trim()) && !/^(?:[a-z]:[\\/]|[\\/]{2}|\/)/i.test(path);
  const result = useQuery({
    queryKey: ['resolved-file-path', current, kind],
    queryFn: ({ signal }) => {
      const query = new URLSearchParams({ path: current, kind: kind ?? 'workspace' });
      return api<{ path: string }>('/workspace/resolve-path?' + query, 'GET', undefined, signal);
    },
    enabled: relative && path === current,
    retry: false,
  });
  if (!relative || path !== current) return null;
  if (result.isError) return <small className="resolved-file-path">{result.error.message}</small>;
  return result.data?.path
    ? <details className="resolved-file-path" onClick={event => event.stopPropagation()}>
      <summary>Show resolved path</summary>
      <code>{result.data.path}</code>
    </details>
    : null;
}
