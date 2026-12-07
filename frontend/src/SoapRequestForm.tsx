import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { useState } from 'react';
import { Copy, Plus, Trash2 } from './icons';

const envelopeNamespaces = {
  '1.1': 'http://schemas.xmlsoap.org/soap/envelope/',
  '1.2': 'http://www.w3.org/2003/05/soap-envelope',
};
const xmlns = 'http://www.w3.org/2000/xmlns/';

function directText(element: Element) {
  return Array.from(element.childNodes).filter(node => node.nodeType === Node.TEXT_NODE || node.nodeType === Node.CDATA_SECTION_NODE);
}

function addElement(parent: Element, name: string, namespace: string) {
  const prefix = name.includes(':') ? name.split(':')[0] : null;
  const uri = namespace || parent.lookupNamespaceURI(prefix);
  if (prefix && !uri) throw new Error('Enter a namespace URI for this prefix.');
  const element = parent.ownerDocument.createElementNS(uri, name);
  if (namespace && namespace !== parent.lookupNamespaceURI(prefix)) {
    element.setAttributeNS(xmlns, prefix ? 'xmlns:' + prefix : 'xmlns', namespace);
  }
  parent.append(element);
}

type ElementActions = { disabled: boolean; save: (checkpoint?: boolean) => void };

function AddElement({ parent, disabled, save }: ElementActions & { parent: Element }) {
  const [adding, setAdding] = useState(false);
  const [name, setName] = useState('');
  const [namespace, setNamespace] = useState('');
  const [error, setError] = useState('');
  const reset = () => { setAdding(false); setName(''); setNamespace(''); setError(''); };
  if (!adding) return <Button variant="outline" size="sm" type="button" className="api-add-element" disabled={disabled} onClick={() => setAdding(true)}>
    <Plus size={15}/> Add element
  </Button>;
  return <form className="api-add-form" onSubmit={event => {
    event.preventDefault();
    try {
      addElement(parent, name.trim(), namespace.trim());
      save(true);
      reset();
    } catch (failure) {
      setError(failure instanceof DOMException ? 'Enter a valid XML element name and namespace.' : (failure as Error).message);
    }
  }}>
    <label className="field"><span>Element name</span><Input autoFocus required disabled={disabled} placeholder="dan:OperationList" value={name} onChange={event => setName(event.target.value)}/></label>
    <label className="field"><span>Namespace URI (optional)</span><Input disabled={disabled} placeholder="Use the in-scope namespace" value={namespace} onChange={event => setNamespace(event.target.value)}/></label>
    <Button variant="outline" size="sm" type="submit" disabled={disabled}>Add</Button>
    <Button variant="outline" size="sm" type="button" onClick={reset}>Cancel</Button>
    {error && <small role="alert">{error}</small>}
  </form>;
}

function SoapElement({ element, path, disabled, save }: ElementActions & { element: Element; path: string }) {
  const [collapsed, setCollapsed] = useState(false);
  const children = Array.from(element.children);
  const textNodes = directText(element);
  const value = textNodes.map(node => node.nodeValue ?? '').join('');
  const group = children.length > 0;
  const mixed = group && Boolean(value.trim());
  return <li className="api-tree-element">
    <div className="api-tree-row">
      {group ? <Button variant="outline" size="sm" type="button" className="api-tree-name" aria-expanded={!collapsed} title={path} onClick={() => setCollapsed(value => !value)}>
        <span aria-hidden="true">{collapsed ? '▸' : '▾'}</span> {element.tagName} <small>{children.length}</small>
      </Button> : <span className="api-tree-name" title={path}>{element.tagName}</span>}
      {!group && <Input type="text" aria-label={path} disabled={disabled} value={value} onChange={event => {
        textNodes.forEach(node => node.remove());
        element.prepend(element.ownerDocument.createTextNode(event.target.value));
        save();
      }}/>}
      <div className="api-tree-actions">
        <Button variant="outline" size="sm" type="button" disabled={disabled} title="Duplicate element" aria-label={'Duplicate ' + path} onClick={() => {
          element.after(element.cloneNode(true));
          save(true);
        }}><Copy size={15}/></Button>
        <Button variant="outline" size="sm" type="button" disabled={disabled} title="Remove element" aria-label={'Remove ' + path} onClick={() => {
          element.remove();
          save(true);
        }}><Trash2 size={15}/></Button>
      </div>
    </div>
    {!collapsed && <div className="api-tree-children">
      {group && <SoapChildren parent={element} path={path} disabled={disabled} save={save}/>}
      {mixed && <small className="api-template-help">Edit text between elements in Raw XML.</small>}
      {!(group ? mixed : value.trim()) && <AddElement parent={element} disabled={disabled} save={save}/>}
    </div>}
  </li>;
}

function SoapChildren({ parent, path, disabled, save }: ElementActions & { parent: Element; path: string }) {
  const counts = new Map<string, number>();
  return <ul className="api-tree">{Array.from(parent.children).map(element => {
    const count = (counts.get(element.tagName) ?? 0) + 1;
    counts.set(element.tagName, count);
    const childPath = path + '/' + element.tagName + '[' + count + ']';
    return <SoapElement key={childPath} element={element} path={childPath} disabled={disabled} save={save}/>;
  })}</ul>;
}

export function SoapRequestForm({ template, version, disabled, onChange }: {
  template: string; version: string; disabled: boolean; onChange: (value: string, checkpoint?: boolean) => void;
}) {
  const namespace = version === '1.2' ? envelopeNamespaces['1.2'] : envelopeNamespaces['1.1'];
  const source = template.trim() ? template : '<soap:Envelope xmlns:soap="' + namespace + '"><soap:Body/></soap:Envelope>';
  const doc = new DOMParser().parseFromString(source, 'application/xml');
  const envelope = doc.documentElement;
  const body = Array.from(envelope.children).find(element => element.localName === 'Body' && element.namespaceURI === envelope.namespaceURI);
  if (envelope.localName !== 'Envelope' || !Object.values(envelopeNamespaces).includes(envelope.namespaceURI ?? '') || !body) {
    return <p className="api-empty-state">Open Raw XML and enter a complete SOAP envelope with a Body and its namespace declarations.</p>;
  }
  const save = (checkpoint = false) => {
    const declaration = template.match(/^<\?xml\s[\s\S]*?\?>/)?.[0];
    const xml = new XMLSerializer().serializeToString(doc);
    onChange(declaration && !xml.startsWith('<?xml') ? declaration + '\n' + xml : xml, checkpoint);
  };
  return <div className="api-soap-form">
    <SoapChildren parent={body} path="" disabled={disabled} save={save}/>
    <AddElement parent={body} disabled={disabled} save={save}/>
  </div>;
}
