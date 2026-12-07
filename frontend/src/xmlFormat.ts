export function formatXml(xml: string): string {
  if (typeof DOMParser !== 'undefined') {
    const parsed = new DOMParser().parseFromString(xml, 'application/xml');
    if (parsed.getElementsByTagName('parsererror').length) return xml;
  }
  const tokens = xml.match(/<!--[\s\S]*?-->|<!\[CDATA\[[\s\S]*?\]\]>|<\?[\s\S]*?\?>|<!DOCTYPE[^>]*>|<[^>]+>|[^<]+/gi)?.map(token => token.trim()).filter(Boolean);
  if (!tokens?.length) return xml;
  const output: string[] = [];
  let depth = 0;
  const indent = () => '  '.repeat(Math.max(depth, 0));
  for (let i = 0; i < tokens.length; i++) {
    const token = tokens[i];
    if (token.startsWith('</')) {
      depth = Math.max(0, depth - 1);
      output.push(indent() + token);
      continue;
    }
    if (token.startsWith('<') && !token.startsWith('<?') && !token.startsWith('<!')) {
      const next = tokens[i + 1];
      const close = tokens[i + 2];
      if (!token.endsWith('/>') && next && !next.startsWith('<') && close?.startsWith('</')) {
        output.push(indent() + token + next + close);
        i += 2;
        continue;
      }
      output.push(indent() + token);
      if (!token.endsWith('/>')) depth++;
      continue;
    }
    if (token.startsWith('<?') || token.startsWith('<!')) output.push(indent() + token);
    else output.push(indent() + token);
  }
  return output.join('\n');
}
