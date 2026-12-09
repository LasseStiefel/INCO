import { useEffect, useRef } from 'react';
import type * as Monaco from 'monaco-editor';

function resolveEditorColor(context: CanvasRenderingContext2D, value: string) {
  context.clearRect(0, 0, 1, 1);
  context.fillStyle = value;
  context.fillRect(0, 0, 1, 1);
  const [red, green, blue, alpha] = context.getImageData(0, 0, 1, 1).data;
  const channels = alpha === 255 ? [red, green, blue] : [red, green, blue, alpha];
  return '#' + channels.map((channel) => channel.toString(16).padStart(2, '0')).join('');
}

export function CodeEditor({
  value,
  language,
  disabled,
  onChange,
  formatTrigger,
  ariaLabel,
}: {
  value: string;
  language: 'python' | 'typescript' | 'xml';
  disabled?: boolean;
  onChange: (value: string) => void;
  formatTrigger?: number;
  ariaLabel: string;
}) {
  const host = useRef<HTMLDivElement>(null);
  const editor = useRef<Monaco.editor.IStandaloneCodeEditor | null>(null);
  const latestOnChange = useRef(onChange);
  latestOnChange.current = onChange;

  useEffect(() => {
    let disposed = false;
    let subscription: Monaco.IDisposable | undefined;
    let themeObserver: MutationObserver | undefined;
    void import('./monacoSetup').then(({ monaco }) => {
      if (disposed || !host.current) return;
      const element = host.current;
      const root = document.documentElement;
      const pixel = document.createElement('canvas');
      pixel.width = pixel.height = 1;
      const context = pixel.getContext('2d', { willReadFrequently: true });
      const syncTheme = () => {
        const dark = getComputedStyle(root).colorScheme === 'dark';
        const tokens = {
          'editor.background': '--card',
          'editor.foreground': '--card-foreground',
          'editorLineNumber.foreground': '--muted-foreground',
          'editorLineNumber.activeForeground': '--foreground',
          'editor.lineHighlightBackground': '--muted',
          'editor.selectionBackground': '--editor-selection',
          'editor.inactiveSelectionBackground': '--muted',
          'editorWidget.background': '--popover',
          'editorWidget.border': '--border',
          'editorCursor.foreground': '--primary',
          focusBorder: '--ring',
        };
        const colors: Monaco.editor.IColors = {};
        const style = getComputedStyle(element);
        for (const [key, token] of Object.entries(tokens)) {
          const value = style.getPropertyValue(token).trim();
          if (value && context) colors[key] = resolveEditorColor(context, value);
        }
        const theme = dark ? 'simbridge-dark' : 'simbridge-light';
        monaco.editor.defineTheme(theme, {
          base: dark ? 'vs-dark' : 'vs',
          inherit: true,
          colors,
          rules: [],
        });
        monaco.editor.setTheme(theme);
      };
      syncTheme();
      themeObserver = new MutationObserver(syncTheme);
      themeObserver.observe(root, { attributes: true, attributeFilter: ['class', 'style'] });
      editor.current = monaco.editor.create(host.current, {
        value,
        language,
        ariaLabel,
        readOnly: disabled,
        automaticLayout: true,
        minimap: { enabled: false },
        fontSize: 12,
        tabSize: 2,
        scrollBeyondLastLine: false,
        wordWrap: 'on',
        formatOnPaste: language === 'xml',
      });
      subscription = editor.current.onDidChangeModelContent(() =>
        latestOnChange.current(editor.current?.getValue() ?? ''),
      );
    });
    return () => {
      disposed = true;
      themeObserver?.disconnect();
      subscription?.dispose();
      editor.current?.dispose();
      editor.current = null;
    };
  }, [language]);

  useEffect(() => {
    const model = editor.current?.getModel();
    if (model && model.getValue() !== value) model.setValue(value);
  }, [value]);
  useEffect(() => {
    editor.current?.updateOptions({ ariaLabel, readOnly: disabled });
  }, [ariaLabel, disabled]);
  useEffect(() => {
    if (formatTrigger !== undefined)
      void editor.current?.getAction('editor.action.formatDocument')?.run();
  }, [formatTrigger]);

  return <div className="code-editor" ref={host} onKeyDown={(event) => event.stopPropagation()} />;
}
