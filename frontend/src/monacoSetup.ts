import * as monaco from 'monaco-editor/esm/vs/editor/editor.api';
import EditorWorker from 'monaco-editor/esm/vs/editor/editor.worker?worker';
import TypeScriptWorker from 'monaco-editor/esm/vs/language/typescript/ts.worker?worker';
import 'monaco-editor/esm/vs/language/typescript/monaco.contribution';
import 'monaco-editor/esm/vs/basic-languages/python/python.contribution';
import 'monaco-editor/esm/vs/basic-languages/xml/xml.contribution';
import { formatXml } from './xmlFormat';

monaco.languages.registerDocumentFormattingEditProvider('xml', {
  provideDocumentFormattingEdits(model) {
    const formatted = formatXml(model.getValue());
    return [{ range: model.getFullModelRange(), text: formatted }];
  },
});

self.MonacoEnvironment = {
  getWorker(_moduleId: string, label: string) {
    return label === 'typescript' || label === 'javascript' ? new TypeScriptWorker() : new EditorWorker();
  },
};

monaco.languages.typescript.typescriptDefaults.setCompilerOptions({
  target: monaco.languages.typescript.ScriptTarget.ES2020,
  allowNonTsExtensions: true,
  noEmit: true,
});
monaco.languages.typescript.typescriptDefaults.addExtraLib(
  'declare const input_table: any[];\ndeclare const input_sources: Record<string, any>;\ndeclare let output_table: any;\ndeclare const process: { env: Record<string, string | undefined> };',
  'workflow-globals.d.ts',
);

export { monaco };
