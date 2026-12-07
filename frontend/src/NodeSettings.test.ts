import { describe, expect, it } from 'vitest';
import { fieldGroups, nodeSummary } from './NodeSettings';
import type { Component, Definition, Field, GraphNode } from './types';
const field = (key: string): Field => ({ key, label: key, kind: 'Text', required: false, placeholder: '' });
const definition = { displayName: 'Example', actions: [{ key: 'fetch', label: 'Fetch table' }] } as Definition;
const node: GraphNode = { id: 'node', connectorId: 'component', x: 0, y: 0, actions: [] };
const component = (type: string, settings: Record<string, unknown>): Component => ({ id: 'component', name: 'Example', type, enabled: true, lastUpdate: '', settings });
describe('node presentation', () => {
  it('preserves unknown fields and assigns each field to exactly one group', () => {
    const fields = ['query', 'timeout_seconds', 'maximum_rows', 'future_option'].map(field);
    const groups = fieldGroups('sql', fields);
    expect(groups.map(g => g.title)).toEqual(['Query', 'Options', 'Execution limits']);
    expect(groups.flatMap(g => g.fields).map(f => f.key).sort()).toEqual(fields.map(f => f.key).sort());
    expect(fieldGroups('future_connector', fields).flatMap(g => g.fields)).toHaveLength(4);
  });
  it('summarizes filenames without exposing full paths and excludes credentials and scripts', () => {
    expect(nodeSummary(component('excel', { file_path: 'C:\\Private\\orders.xlsx' }), node, definition)).toEqual(['Workbook', 'orders.xlsx']);
    expect(nodeSummary(component('python', { script: 'secret = 123\nprint(secret)' }), node, definition)).toEqual(['Script', '2 lines']);
    expect(nodeSummary(component('sql', { profile_id: 'p', profiles: [{ Id: 'p', Name: 'Reporting', Password: 'secret' }] }), node, definition)).toEqual(['Connection', 'Reporting']);
  });
  it('reflects breakpoint actions and schema confirmation state', () => {
    expect(nodeSummary(component('debug', {}), { ...node, actions: [{ action: 'debug_breakpoint', enabled: true, outputPath: '' }] }, definition)[1]).toBe('Manual breakpoint');
    expect(nodeSummary(component('data_checker', { input_schema_mode: 'automatic' }), node, definition)[1]).toContain('needs confirmation');
    expect(nodeSummary(component('data_checker', { input_schema_confirmed: true }), node, definition)[1]).toContain('confirmed');
  });
});
