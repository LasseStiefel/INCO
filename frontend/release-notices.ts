import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { join, relative, resolve } from 'node:path';
import type { Plugin } from 'vite';

const noticeName = /^(licen[cs]es?|notice|third[-_. ]?party[-_. ]?notices?|copying|copyright)(?:[._-].*)?$/i;

export function releaseNotices(frontendRoot: string): Plugin {
  const packageRoots = new Set<string>();
  const nodeModules = resolve(frontendRoot, 'node_modules');

  function addPackage(moduleId: string) {
    const components = relative(nodeModules, moduleId.replace(/\?.*$/, '')).split(/[\\/]/);
    if (components[0] === '..' || components.length < 2) return;
    const nestedModules = components.lastIndexOf('node_modules');
    const start = nestedModules + 1;
    const end = start + (components[start]?.startsWith('@') ? 2 : 1);
    const root = join(nodeModules, ...components.slice(0, end));
    if (existsSync(join(root, 'package.json'))) packageRoots.add(root);
  }

  return {
    name: 'simbridge-release-notices',
    apply: 'build',
    generateBundle(_options, bundle) {
      packageRoots.clear();
      // Vite injects runtime helpers through virtual modules outside node_modules.
      addPackage(join(nodeModules, 'vite', 'package.json'));
      for (const output of Object.values(bundle)) {
        if (output.type === 'chunk') {
          for (const [moduleId, module] of Object.entries(output.modules)) {
            if (module.renderedLength > 0) addPackage(moduleId);
          }
        } else {
          for (const file of output.originalFileNames) addPackage(resolve(frontendRoot, file));
        }
      }

      // Stylesheets inlined by Tailwind do not appear in the rendered JS module list.
      for (const file of this.getWatchFiles()) {
        if (file.endsWith('.css')) addPackage(file);
      }
      const stylesheet = readFileSync(join(frontendRoot, 'src', 'index.css'), 'utf8');
      for (const [, dependency] of stylesheet.matchAll(/^@import ["'](@[^/]+\/[^/"']+|[^.@/"'][^/"']*)/gm)) {
        addPackage(join(nodeModules, dependency, 'package.json'));
      }

      const missing: string[] = [];
      const sections = [...packageRoots].sort().map(root => {
        const { name, version, license } = JSON.parse(readFileSync(join(root, 'package.json'), 'utf8'));
        let noticeRoot = root;
        if (name === 'react-remove-scroll-bar' && version === '2.3.8') {
          noticeRoot = resolve(frontendRoot, '../third_party/npm-notices/react-remove-scroll-bar-2.3.8');
        }
        const notices = readdirSync(noticeRoot, { withFileTypes: true })
          .filter(entry => entry.isFile() && noticeName.test(entry.name))
          .map(entry => entry.name).sort();
        if (notices.length === 0) missing.push(`${name}@${version}`);
        const sections = [
          `${name}@${version} (${license})`,
          ...notices.map(file => `${file}\n\n${readFileSync(join(noticeRoot, file), 'utf8').trimEnd()}`),
        ];
        if (name === 'monaco-editor') {
          sections.push(
            'Codicons icon font by Microsoft Corporation and contributors (CC BY 4.0)\nhttps://github.com/microsoft/vscode-codicons',
            readFileSync(resolve(frontendRoot, '../third_party/npm-notices/Codicons.LICENSE.txt'), 'utf8').trimEnd(),
          );
        }
        return sections.join('\n\n');
      });
      if (missing.length) this.error(`Missing redistribution notices for ${missing.join(', ')}.`);
      this.emitFile({
        type: 'asset',
        fileName: 'THIRD-PARTY-NOTICES.txt',
        source: 'Third-party notices for the bundled SimBridge frontend\n\n' + sections.join('\n\n---\n\n') + '\n',
      });
    },
  };
}
