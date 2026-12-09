import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { basename, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const [publish, assetsPath] = process.argv.slice(2);
const readJson = path => JSON.parse(readFileSync(path, 'utf8').replace(/^\uFEFF/, ''));
const deps = readJson(join(publish, 'SimBridge.Desktop.deps.json'));
const assets = readJson(assetsPath);
const upstream = fileURLToPath(new URL('../third_party/nuget-notices/', import.meta.url));
const sources = readJson(join(upstream, 'sources.json'));
const noticeName = /^(licen[cs]es?|notice|third[-_. ]?party[-_. ]?notices?|copying|copyright)(?:[._-].*)?$/i;
const output = join(publish, 'licenses', 'dotnet');
const index = ['Licenses and notices for NuGet and .NET runtime binaries in this build', ''];

for (const [key, files] of Object.entries(deps.targets[deps.runtimeTarget.name])) {
  const { type } = deps.libraries[key];
  if (type !== 'package' && type !== 'runtimepack') continue;
  const [id, version] = key.replace(/^runtimepack\./, '').split('/');
  if (type === 'package' && !Object.keys({ ...files.runtime, ...files.native, ...files.resources })
    .some(file => basename(file) !== '_._' && existsSync(join(publish, basename(file))))) continue;

  const packagePath = assets.libraries[key]?.path ?? `${id.toLowerCase()}/${version}`;
  const local = Object.keys(assets.packageFolders).map(root => join(root, packagePath)).find(existsSync);
  if (!local) throw new Error(`Missing restored NuGet directory for ${id}/${version}`);
  const notices = new Map(readdirSync(local, { withFileTypes: true })
    .filter(file => file.isFile() && noticeName.test(file.name))
    .map(file => [file.name, join(local, file.name)]));
  const urls = [];
  for (const [group, source] of Object.entries(sources)) {
    if (!source.packages.includes(`${id}/${version}`)) continue;
    for (const [file, url] of Object.entries(source.files)) {
      notices.set(file, join(upstream, group, file));
      urls.push(url);
    }
  }
  if (id === 'Humanizer.Core' && version === '2.14.1') {
    notices.set('LICENSE.txt', fileURLToPath(new URL('../third_party/json-everything/Humanizer.LICENSE.txt', import.meta.url)));
  }
  if (![...notices.keys()].some(file => /^(license|licence|copying)(?:[._-]|$)/i.test(file))) {
    throw new Error(`Missing redistribution license for ${id}/${version}. Supply the upstream license in third_party/nuget-notices.`);
  }
  const folder = `${id}-${version}`;
  const destination = join(output, folder);
  mkdirSync(destination, { recursive: true });
  for (const [name, source] of notices) copyFileSync(source, join(destination, name));
  index.push(`${id} ${version} — ${folder}/`, ...urls, '');
}

writeFileSync(join(output, 'README.txt'), index.join('\n') + '\n');
