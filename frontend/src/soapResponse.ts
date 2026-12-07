const wsdl = 'http://schemas.xmlsoap.org/wsdl/';
const xsd = 'http://www.w3.org/2001/XMLSchema';

export type SoapResponseElement = {
  name: string;
  qualifiedName: string;
  occurs: string;
  children: SoapResponseElement[];
  unresolved?: boolean;
};

export function readSoapResponse(operation: Element, schemas: Element[]): SoapResponseElement[] {
  const children = (element: Element, namespace: string, name: string) =>
    Array.from(element.children).filter(child => child.namespaceURI === namespace && child.localName === name);
  const resolve = (context: Element, value: string, namespace: string) => {
    const [prefix, name] = value.includes(':') ? value.split(':', 2) : ['', value];
    return { name, namespace: context.lookupNamespaceURI(prefix || null) ?? namespace };
  };
  const target = (schema: Element) => schema.getAttribute('targetNamespace') ?? '';
  const schemaOf = (element: Element) => schemas.find(schema => schema.contains(element))!;
  const find = (context: Element, value: string, kind: string) => {
    const key = resolve(context, value, target(schemaOf(context)));
    return schemas.filter(schema => target(schema) === key.namespace)
      .flatMap(schema => children(schema, xsd, kind))
      .find(element => element.getAttribute('name') === key.name);
  };

  const output = children(operation, wsdl, 'output')[0];
  const messageName = output?.getAttribute('message');
  if (!output || !messageName) return [];
  const definitions = operation.ownerDocument.documentElement;
  const key = resolve(output, messageName, definitions.getAttribute('targetNamespace') ?? '');
  if (key.namespace !== (definitions.getAttribute('targetNamespace') ?? '')) return [];
  const message = children(definitions, wsdl, 'message').find(element => element.getAttribute('name') === key.name);
  if (!message) return [];

  let remaining = 200;
  function readElement(element: Element, ancestors: ReadonlySet<Element>, depth: number): SoapResponseElement {
    remaining--;
    const schema = schemaOf(element);
    const ref = element.getAttribute('ref');
    const referenced = ref ? find(element, ref, 'element') : undefined;
    const declaration = referenced ?? element;
    const declarationSchema = referenced ? schemaOf(referenced) : schema;
    const name = declaration.getAttribute('name') ?? (ref ? resolve(element, ref, target(schema)).name : '');
    const qualified = declaration.parentElement === declarationSchema ||
      (declaration.getAttribute('form') ?? declarationSchema.getAttribute('elementFormDefault')) === 'qualified';
    const namespace = ref ? resolve(element, ref, target(schema)).namespace : qualified ? target(declarationSchema) : '';
    const min = element.getAttribute('minOccurs') ?? '1';
    const max = element.getAttribute('maxOccurs') ?? '1';
    const result: SoapResponseElement = {
      name,
      qualifiedName: namespace ? `{${namespace}}${name}` : name,
      occurs: min === max ? min : `${min}–${max === 'unbounded' ? 'many' : max}`,
      children: [],
    };
    if (depth >= 12 || ancestors.has(declaration) || (ref && !referenced)) {
      result.unresolved = true;
      return result;
    }
    const seen = new Set(ancestors).add(declaration);
    const type = declaration.getAttribute('type');
    const complex = children(declaration, xsd, 'complexType')[0] ??
      (type ? find(declaration, type, 'complexType') : undefined);
    if (!complex && type && resolve(declaration, type, target(declarationSchema)).namespace !== xsd &&
      !find(declaration, type, 'simpleType')) result.unresolved = true;
    if (!complex) return result;
    const particles = (container: Element, types: ReadonlySet<Element>): Element[] => {
      const list: Element[] = [];
      for (const item of Array.from(container.children)) {
        if (item.namespaceURI !== xsd) continue;
        switch (item.localName) {
          case 'element': list.push(item); break;
          case 'sequence': case 'all': case 'choice': case 'complexContent': case 'restriction':
            list.push(...particles(item, types));
            break;
          case 'extension': case 'group': {
            const attribute = item.localName === 'group' ? 'ref' : 'base';
            const reference = item.getAttribute(attribute);
            const base = reference ? find(item, reference, item.localName === 'group' ? 'group' : 'complexType') : undefined;
            if (base && !types.has(base)) list.push(...particles(base, new Set(types).add(base)));
            else if (reference && resolve(item, reference, target(schemaOf(item))).namespace !== xsd) result.unresolved = true;
            list.push(...particles(item, types));
            break;
          }
          case 'any': result.unresolved = true; break;
        }
      }
      return list;
    };
    for (const child of particles(complex, new Set([complex]))) {
      if (remaining <= 0) { result.unresolved = true; break; }
      result.children.push(readElement(child, seen, depth + 1));
    }
    return result;
  }

  return children(message, wsdl, 'part').flatMap(part => {
    const value = part.getAttribute('element');
    if (!value || remaining <= 0) return [];
    const name = resolve(part, value, key.namespace);
    const declaration = schemas.filter(schema => target(schema) === name.namespace)
      .flatMap(schema => children(schema, xsd, 'element')).find(element => element.getAttribute('name') === name.name);
    return declaration ? [readElement(declaration, new Set(), 0)] : [];
  });
}
