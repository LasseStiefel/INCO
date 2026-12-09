const fragment = new URLSearchParams(location.hash.slice(1));
const supplied = fragment.get('session');
if (supplied) {
  sessionStorage.setItem('simbridge-session', supplied);
  history.replaceState(null, '', location.pathname);
}
export class ApiError extends Error {
  constructor(public readonly status: number, message: string) { super(message); }
}
export async function api<T>(path: string, method = 'GET', body?: unknown, signal?: AbortSignal): Promise<T> {
  const response = await fetch('/api' + path, {
    method,
    headers: {
      'Content-Type': 'application/json',
      'X-SimBridge-Session': sessionStorage.getItem('simbridge-session') ?? '',
    },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal,
  });
  if (!response.ok) {
    const error = await response.json().catch(() => null);
    throw new ApiError(
      response.status,
      error?.message ??
        (response.status === 401
          ? 'Session expired. Reopen the workspace from its launcher.'
          : `Request failed (${response.status}).`),
    );
  }
  return response.status === 204 ? (undefined as T) : response.json();
}
declare global {
  interface Window {
    simbridgeConfirmClose?: (id: string) => boolean;
    chrome?: {
      webview?: {
        postMessage: (message: unknown) => void;
        addEventListener: (
          type: string,
          callback: (event: { data: { id: string; path?: string } }) => void,
        ) => void;
        removeEventListener: (
          type: string,
          callback: (event: { data: { id: string; path?: string } }) => void,
        ) => void;
      };
    };
  }
}
export function pickFile(): Promise<string | undefined> {
  return pickPath({ type: 'pickFile' });
}
export function pickSaveFile(defaultFileName: string): Promise<string | undefined> {
  return pickPath({ type: 'pickSaveFile', fileName: defaultFileName });
}
export function pickProjectOpen(): Promise<string | undefined> { return pickPath({ type: 'pickProjectOpen' }); }
export function pickProjectSave(): Promise<string | undefined> { return pickPath({ type: 'pickProjectSave' }); }
function pickPath(request: { type: string; fileName?: string }): Promise<string | undefined> {
  const bridge = window.chrome?.webview;
  if (!bridge) return Promise.resolve(undefined);
  return new Promise((resolve) => {
    const id = crypto.randomUUID();
    const listener = (event: { data: { id: string; path?: string } }) => {
      if (event.data.id === id) {
        bridge.removeEventListener('message', listener);
        resolve(event.data.path);
      }
    };
    bridge.addEventListener('message', listener);
    bridge.postMessage({ ...request, id });
  });
}

export function openProjectFolder() {
  window.chrome?.webview?.postMessage({ type: 'openProjectFolder' });
}
