import { MissingVariableAction } from './VariableSetup';
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs';
import { Button } from '@/components/ui/button';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Textarea } from '@/components/ui/textarea';
import { Input } from '@/components/ui/input';
import { Info } from './icons';
import { SettingsSection } from './NodeSettings';
import { lazy, Suspense, useState } from 'react';
import { SoapRequestForm } from './SoapRequestForm';
import type { Component } from './types';
import type { EditConnectorSettings } from './connectorPipeline';
import { formatXml } from './xmlFormat';
import { readSoapResponse, type SoapResponseElement } from './soapResponse';
import { api } from './api';

const CodeEditor = lazy(() =>
  import('./CodeEditor').then((module) => ({ default: module.CodeEditor })),
);

type Operation = {
  id: string;
  name: string;
  action: string;
  namespace: string;
  template: string;
  endpoint: string;
  version: string;
  response: SoapResponseElement[];
};
const soap11 = 'http://schemas.xmlsoap.org/soap/envelope/';
const soap12 = 'http://www.w3.org/2003/05/soap-envelope';
const local = (element: Element | null | undefined) => element?.localName ?? '';
const qlocal = (value: string | null) => (value ?? '').split(':').pop() ?? '';

function childTemplate(declaration: Element, schemas: Element[], depth = 0): string {
  if (depth > 8) return '';
  const children = Array.from(
    declaration.getElementsByTagNameNS('http://www.w3.org/2001/XMLSchema', 'element'),
  ).filter((el) => el !== declaration && el.parentElement?.localName === 'sequence');
  const firstSequence = Array.from(
    declaration.getElementsByTagNameNS('http://www.w3.org/2001/XMLSchema', 'sequence'),
  )[0];
  const direct = firstSequence
    ? Array.from(firstSequence.children).filter((el) => local(el) === 'element')
    : [];
  const source = direct.length ? direct : children;
  if (!source.length) return '';
  return source
    .map((el) => {
      const name = el.getAttribute('name') ?? qlocal(el.getAttribute('ref'));
      let detail = childTemplate(el, schemas, depth + 1);
      if (!detail && el.getAttribute('type')) {
        const typeName = qlocal(el.getAttribute('type'));
        const found = schemas
          .flatMap((s) =>
            Array.from(s.getElementsByTagNameNS('http://www.w3.org/2001/XMLSchema', 'complexType')),
          )
          .find((t) => t.getAttribute('name') === typeName);
        if (found) detail = childTemplate(found, schemas, depth + 1);
      }
      return detail ? `<${name}>${detail}</${name}>` : `<${name}></${name}>`;
    })
    .join('');
}

function importWsdl(xml: string): Operation[] {
  const doc = new DOMParser().parseFromString(xml, 'application/xml');
  if (doc.querySelector('parsererror')) throw new Error('Could not parse the WSDL XML.');
  const schemas = Array.from(
    doc.getElementsByTagNameNS('http://www.w3.org/2001/XMLSchema', 'schema'),
  );
  const bindings = Array.from(doc.getElementsByTagNameNS('http://schemas.xmlsoap.org/wsdl/', 'binding'));
  const result: Operation[] = [];
  for (const binding of bindings) {
    const bindingOps = Array.from(binding.children).filter((el) => local(el) === 'operation');
    const bindingName = binding.getAttribute('name');
    const portType = Array.from(doc.getElementsByTagNameNS('*', 'portType')).find(
      (p) => p.getAttribute('name') === qlocal(binding.getAttribute('type')),
    );
    const soapBinding = Array.from(binding.children).find(element => element.localName === 'binding' &&
      (element.namespaceURI === 'http://schemas.xmlsoap.org/wsdl/soap/' || element.namespaceURI === 'http://schemas.xmlsoap.org/wsdl/soap12/'));
    if (!soapBinding) continue;
    const soapVersion = soapBinding.namespaceURI?.endsWith('/soap12/') ? '1.2' : '1.1';
    const operations = portType
      ? Array.from(portType.children).filter((el) => local(el) === 'operation')
      : bindingOps;
    for (const operation of operations) {
      const name = operation.getAttribute('name') ?? '';
      const bo = bindingOps.find((el) => el.getAttribute('name') === name);
      const actionElement = bo?.getElementsByTagNameNS('*', 'operation')[0];
      const action = actionElement?.getAttribute('soapAction') ?? '';
      const input = Array.from(operation.children).find((el) => local(el) === 'input');
      const message = Array.from(doc.getElementsByTagNameNS('*', 'message')).find(
        (m) => m.getAttribute('name') === qlocal(input?.getAttribute('message') ?? null),
      );
      const part = message && Array.from(message.children).find((el) => local(el) === 'part');
      const elementName = qlocal(part?.getAttribute('element') ?? null) || name;
      let schema = schemas.find((s) =>
        Array.from(s.children).some(
          (el) => local(el) === 'element' && el.getAttribute('name') === elementName,
        ),
      );
      const namespace =
        schema?.getAttribute('targetNamespace') ??
        doc.documentElement.getAttribute('targetNamespace') ??
        '';
      const declaration =
        schema &&
        Array.from(schema.children).find(
          (el) => local(el) === 'element' && el.getAttribute('name') === elementName,
        );
      const nested = declaration ? childTemplate(declaration, schemas) : '';
      const env = soapVersion === '1.2' ? soap12 : soap11;
      const root = `<api:${elementName} xmlns:api="${namespace}">${nested}</api:${elementName}>`;
      const template = `<soap:Envelope xmlns:soap="${env}"><soap:Header/><soap:Body>${root}</soap:Body></soap:Envelope>`;
      const endpoint =
        Array.from(doc.getElementsByTagNameNS('*', 'port'))
          .find((p) => qlocal(p.getAttribute('binding')) === bindingName)
          ?.getElementsByTagNameNS('*', 'address')[0]
          ?.getAttribute('location') ?? '';
      result.push({ id: `${bindingName}:${name}`, name, action, namespace, template, endpoint, version: soapVersion, response: readSoapResponse(operation, schemas) });
    }
  }
  if (!result.length) throw new Error('No SOAP operations were found in this WSDL.');
  return result;
}

export function ApiEditor({ component, disabled, editSettings }: { component: Component; disabled: boolean; editSettings: EditConnectorSettings }) {
  const [operations, setOperations] = useState<Operation[]>([]);
  const [wsdlMessage, setWsdlMessage] = useState<{ text: string; error?: boolean }>();
  const [wsdlUrl, setWsdlUrl] = useState('');
  const [wsdlXml, setWsdlXml] = useState('');
  const [importingWsdl, setImportingWsdl] = useState(false);
  const [formatTrigger, setFormatTrigger] = useState(0);
  const [soapView, setSoapView] = useState('form');
  const settings = component.settings;
  const authentication = String(settings.authentication ?? 'none');
  const template = String(settings.soap_request_template ?? '');
  const selectedOperation = operations.find(operation => operation.name === settings.soap_operation &&
    operation.version === settings.soap_version && operation.action === settings.soap_action);
  const update = (values: Record<string, unknown>) => editSettings(target => { Object.assign(target, values); });
  const importDefinition = async (source: string, load: () => Promise<string>) => {
    setImportingWsdl(true);
    setWsdlMessage(undefined);
    try {
      const xml = await load();
      if (xml.length > 2 * 1024 * 1024) throw new Error('WSDL documents are limited to 2 MB.');
      if (/<!DOCTYPE\b/i.test(xml)) throw new Error('WSDL documents cannot include a document type declaration.');
      const found = importWsdl(xml);
      setOperations(found);
      setWsdlMessage({ text: `Found ${found.length} SOAP ${found.length === 1 ? 'operation' : 'operations'}.` });
      update({ wsdl_source: source, mode: 'soap', soap_operation: '', soap_response_shape: [], soap_response_path: [] });
    } catch (error) {
      setWsdlMessage({ text: error instanceof Error ? error.message : 'WSDL import failed.', error: true });
    } finally {
      setImportingWsdl(false);
    }
  };
  const selectOperation = (id: string) => {
    const op = operations.find((o) => o.id === id);
    if (op)
      update({
        soap_operation: op.name,
        soap_action: op.action,
        soap_namespace: op.namespace,
        soap_request_template: formatXml(op.template),
        endpoint: op.endpoint || settings.endpoint,
        soap_version: op.version,
        soap_response_shape: op.response,
        soap_response_path: [],
      });
  };
  const input = (key: string, label: string, type = 'text') => (
    <label className="field" key={key}>
      <span>{label}</span>
      <Input
        disabled={disabled}
        type={type}
        value={String(settings[key] ?? '')}
        onChange={(e) =>
          update({ [key]: type === 'number' ? Number(e.target.value) : e.target.value })
        }
      />
    </label>
  );
  return (
        <div className={`api-editor ${settings.mode === 'soap' ? 'api-editor-soap' : ''}`}>
          <div className="api-connection">
            <SettingsSection title="Request">
              <label className="field">
                <span>Operation mode</span>
                <NativeSelect aria-label="Operation mode" disabled={disabled}
                  value={String(settings.operation_mode ?? (settings.mode === 'soap' || ['GET', 'HEAD'].includes(String(settings.method ?? 'GET')) ? 'read' : 'write'))}
                  onChange={event => {
                    const operation_mode = event.target.value;
                    update(settings.mode === 'soap' ? { operation_mode } : { operation_mode, method: operation_mode === 'read' ? 'GET' : 'POST' });
                  }}>
                  <NativeSelectOption value="read">Read</NativeSelectOption>
                  <NativeSelectOption value="write">Write</NativeSelectOption>
                </NativeSelect>
                {settings.mode === 'soap' && <small>SOAP uses POST for both modes. Choose the mode that matches the operation.</small>}
              </label>
              {input('endpoint', 'Endpoint URL')}
              <label className="field">
                <span>Protocol</span>
                <NativeSelect
                  aria-label="Protocol"
                  disabled={disabled}
                  value={String(settings.mode ?? 'rest')}
                  onChange={(e) => {
                    const mode = e.target.value;
                    const operation = settings.operation_mode;
                    if (mode === 'rest' && operation === 'read') update({ mode, method: 'GET' });
                    else if (mode === 'rest' && operation === 'write') update({ mode, method: 'POST' });
                    else update({ mode });
                  }}
                >
                  <NativeSelectOption value="rest">REST</NativeSelectOption>
                  <NativeSelectOption value="soap">SOAP</NativeSelectOption>
                </NativeSelect>
              </label>
              {settings.mode === 'soap' && (
                <>
                  <SettingsSection title="Import WSDL">
                    <Tabs defaultValue="file">
                      <TabsList aria-label="WSDL import source">
                        <TabsTrigger value="file" disabled={importingWsdl}>File</TabsTrigger>
                        <TabsTrigger value="url" disabled={importingWsdl}>URL</TabsTrigger>
                        <TabsTrigger value="xml" disabled={importingWsdl}>Paste XML</TabsTrigger>
                      </TabsList>
                      <TabsContent value="file">
                        <label className="field">
                          <span>WSDL file</span>
                          <Input type="file" accept=".wsdl,.xml,text/xml,application/xml"
                            disabled={disabled || importingWsdl}
                            onChange={event => {
                              const file = event.target.files?.[0];
                              if (!file) return;
                              event.target.value = '';
                              void importDefinition(file.name, async () => {
                                if (file.size > 2 * 1024 * 1024) throw new Error('WSDL documents are limited to 2 MB.');
                                const bytes = new Uint8Array(await file.arrayBuffer());
                                const encoding = bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf-16le'
                                  : bytes[0] === 0xfe && bytes[1] === 0xff ? 'utf-16be' : 'utf-8';
                                return new TextDecoder(encoding).decode(bytes);
                              });
                            }} />
                        </label>
                      </TabsContent>
                      <TabsContent value="url">
                        <form className="grid gap-2" onSubmit={event => {
                          event.preventDefault();
                          const url = wsdlUrl.trim();
                          void importDefinition(url, async () => (await api<{ xml: string }>('/wsdl/download', 'POST', { url })).xml);
                        }}>
                          <label className="field">
                            <span>WSDL URL</span>
                            <Input type="url" required value={wsdlUrl} onChange={event => setWsdlUrl(event.target.value)}
                              disabled={disabled || importingWsdl} placeholder="https://service.example/api?wsdl" />
                          </label>
                          <Button type="submit" variant="outline" className="justify-self-start"
                            disabled={disabled || importingWsdl || !wsdlUrl.trim()}>
                            {importingWsdl ? 'Downloading…' : 'Download WSDL'}
                          </Button>
                        </form>
                      </TabsContent>
                      <TabsContent value="xml">
                        <form className="grid gap-2" onSubmit={event => {
                          event.preventDefault();
                          void importDefinition('Pasted XML', async () => wsdlXml);
                        }}>
                          <label className="field">
                            <span>WSDL XML</span>
                            <Textarea aria-label="WSDL XML" rows={5} value={wsdlXml} onChange={event => setWsdlXml(event.target.value)}
                              disabled={disabled || importingWsdl} />
                          </label>
                          <Button type="submit" variant="outline" className="justify-self-start"
                            disabled={disabled || importingWsdl || !wsdlXml.trim()}>Import XML</Button>
                        </form>
                      </TabsContent>
                    </Tabs>
                    {wsdlMessage && <p role={wsdlMessage.error ? 'alert' : 'status'}
                      className={wsdlMessage.error ? 'text-destructive' : 'text-muted-foreground'}>{wsdlMessage.text}</p>}
                  </SettingsSection>
                  {!!operations.length && (
                    <label className="field">
                      <span>Operation</span>
                      <NativeSelect
                        aria-label="SOAP operation"
                        disabled={disabled}
                        value={selectedOperation?.id ?? ''}
                        onChange={(e) => selectOperation(e.target.value)}
                      >
                        <NativeSelectOption value="">Select operation</NativeSelectOption>
                        {operations.map((o) => (
                          <NativeSelectOption key={o.id} value={o.id}>
                            {operations.some(other => other.id !== o.id && other.name === o.name)
                              ? `${o.name} (SOAP ${o.version})` : o.name}
                          </NativeSelectOption>
                        ))}
                      </NativeSelect>
                    </label>
                  )}
                  {input('wsdl_source', 'WSDL source')}
                  {input('soap_action', 'SOAP action')}
                  <label className="field">
                    <span>SOAP version</span>
                    <NativeSelect
                      aria-label="SOAP version"
                      disabled={disabled}
                      value={String(settings.soap_version ?? '1.1')}
                      onChange={(e) => update({ soap_version: e.target.value })}
                    >
                      <NativeSelectOption value="1.1">1.1</NativeSelectOption>
                      <NativeSelectOption value="1.2">1.2</NativeSelectOption>
                    </NativeSelect>
                  </label>
                </>
              )}
              {settings.mode !== 'soap' && (
                <>
                  <label className="field">
                    <span>HTTP method</span>
                    <NativeSelect
                      aria-label="HTTP method"
                      disabled={disabled}
                      value={String(settings.method ?? 'GET')}
                      onChange={(e) => update({ method: e.target.value })}
                    >
                      {((settings.operation_mode ?? (['GET', 'HEAD'].includes(String(settings.method ?? 'GET')) ? 'read' : 'write')) === 'read' ? ['GET', 'HEAD'] : ['POST', 'PUT', 'PATCH', 'DELETE']).map((m) => (
                        <NativeSelectOption key={m}>{m}</NativeSelectOption>
                      ))}
                    </NativeSelect>
                  </label>
                  <label className="field">
                    <span>Request body</span>
                    <NativeSelect
                      aria-label="Request body"
                      disabled={disabled}
                      value={String(settings.body_mode ?? 'workflow')}
                      onChange={(e) => update({ body_mode: e.target.value })}
                    >
                      <NativeSelectOption value="workflow">
                        Incoming workflow table
                      </NativeSelectOption>
                      <NativeSelectOption value="json">Custom JSON</NativeSelectOption>
                      <NativeSelectOption value="none">No body</NativeSelectOption>
                    </NativeSelect>
                  </label>
                  {settings.body_mode === 'json' && (
                    <label className="field">
                      <span>JSON body</span>
                      <Textarea
                        aria-label="JSON body"
                        rows={5}
                        disabled={disabled}
                        value={String(settings.request_body ?? '')}
                        onChange={(e) => update({ request_body: e.target.value })}
                      />
                    </label>
                  )}
                  <label className="field">
                    <span>Query parameters (JSON object)</span>
                    <Textarea
                      aria-label="Query parameters (JSON object)"
                      rows={3}
                      disabled={disabled}
                      value={String(settings.query_parameters_json ?? '{}')}
                      onChange={(e) => update({ query_parameters_json: e.target.value })}
                    />
                  </label>
                </>
              )}
            </SettingsSection>
            <SettingsSection title="Authentication">
              <label className="field">
                <span>Authentication</span>
                <NativeSelect
                  aria-label="API authentication"
                  disabled={disabled}
                  value={authentication}
                  onChange={(e) => update({ authentication: e.target.value })}
                >
                  <NativeSelectOption value="none">None</NativeSelectOption>
                  <NativeSelectOption value="bearer">Bearer token</NativeSelectOption>
                  <NativeSelectOption value="basic">Basic</NativeSelectOption>
                  <NativeSelectOption value="api_key">API key</NativeSelectOption>
                </NativeSelect>
              </label>
              {authentication !== 'none' && (
                <>
                  {authentication === 'basic' && input('username', 'Username')}
                  <div className="secret-variable-field">
                    {input('secret_environment_variable', 'Secret environment variable name')}
                    <MissingVariableAction variable={String(settings.secret_environment_variable ?? '')} disabled={disabled} />
                  </div>
                  <small><Info size={14} aria-label="The project stores this system variable name, not the secret value." />
                    Store the secret under Settings &gt; System Variables, then enter its variable
                    name here. The project saves the variable name, not its value.
                  </small>
                  {authentication === 'api_key' && input('api_key_header', 'API key header')}
                </>
              )}
            </SettingsSection>
            <SettingsSection title="Headers and limits">
              <label className="field">
                <span>Additional headers (JSON object)</span>
                <Textarea
                  aria-label="Additional headers (JSON object)"
                  rows={3}
                  disabled={disabled}
                  value={String(settings.headers_json ?? '{}')}
                  onChange={(e) => update({ headers_json: e.target.value })}
                />
              </label>
              {input('timeout_seconds', 'Timeout (seconds)', 'number')}
            </SettingsSection>
          </div>
          {settings.mode === 'soap' && (
            <Tabs className="api-request-editor" value={soapView} onValueChange={setSoapView}>
              <div className="api-request-head">
                <div>
                  <strong>SOAP request</strong>
                  {Boolean(settings.soap_operation) && (
                    <small>{String(settings.soap_operation)}</small>
                  )}
                </div>
                <TabsList aria-label="SOAP request view">
                  <TabsTrigger value="form">Form</TabsTrigger>
                  <TabsTrigger value="raw">Raw XML</TabsTrigger>
                </TabsList>
              </div>
              <TabsContent value="form">
                <SoapRequestForm
                  template={template}
                  version={String(settings.soap_version ?? '1.1')}
                  disabled={disabled}
                  onChange={(value) =>
                    update({ soap_request_template: value })
                  }
                />
              </TabsContent>
              <TabsContent value="raw">
                <div className="api-xml-toolbar">
                  <Button
                    variant="outline"
                    size="sm"
                    type="button"
                    disabled={disabled}
                    onClick={() => setFormatTrigger((value) => value + 1)}
                  >
                    Format XML
                  </Button>
                  <small>Shift+Alt+F in the editor</small>
                </div>
                <div className="api-raw-editor">
                  <Suspense
                    fallback={
                      <Textarea
                        aria-label="SOAP request XML"
                        rows={12}
                        disabled={disabled}
                        value={template}
                        onChange={(e) => update({ soap_request_template: e.target.value })}
                      />
                    }
                  >
                    <CodeEditor
                      language="xml"
                    ariaLabel="SOAP request XML"
                      value={template}
                      disabled={disabled}
                      onChange={(value) => update({ soap_request_template: value })}
                      formatTrigger={formatTrigger}
                    />
                  </Suspense>
                </div>
              </TabsContent>
              <small className="api-template-help">
                Use {'{{table_xml}}'} to insert each incoming table row as a row element.
              </small>
            </Tabs>
          )}
        </div>
  );
}
