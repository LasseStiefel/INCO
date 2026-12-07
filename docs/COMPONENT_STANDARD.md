# ◇ Component Standard

Workflow connections carry both execution dependencies and in-memory data. Runtime records are not written to disk unless the workflow contains **Save Data**. Configuration documents are still persisted normally.

## Implementing a component

Store component implementations under `Components/Tools/`, `Components/Connectors/`, `Components/System/`, or `Components/Advanced/` to match their `ComponentCategory`. Put shared registration and runtime infrastructure under `Components/Infrastructure/`.

Register a `ConnectorDefinition<TSettings>` with its fields, actions, category, and `AcceptsData` / `ProducesData` port metadata. Implement `ConnectorBase.ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)` and return a `ComponentExecutionResult` containing data, a progress message, and an optional Gate verdict.

Simple sources can implement `FetchJson()` or cancellation-aware `FetchDataAsync(token)` and inherit the execution adapter. The `fetch_to_json` action produces records in memory. Only the `save_json` action uses output path and mode.

Exchange tabular data as `{ "table": [...] }`. Each row has the same named columns, and non-null cells in each column share a scalar JSON type. Use `JsonStore.ValidateTable` at file and integration boundaries. `WorkflowData` validates packages entering the graph and keeps a separate copy for each branch.

Do not store run inputs on component instances: persistent service instances can outlive runs. Use the execution arguments and result. Copies isolate mutable JSON nodes between branches. Never write intermediate files as a way to pass data.

### Implementation checklist

1. Add a settings type with explicit defaults and validation for values that affect external calls or file paths.
2. Add a `ConnectorDefinition<TSettings>` describing type, display name, category, help text, fields, actions, and input/output metadata.
3. Implement the action in a `ConnectorBase` subclass. Use the supplied cancellation token for I/O and long-running work; return useful progress/error messages.
4. For a long-lived service, implement start/stop and avoid putting per-run input on the service instance.
5. Add integration checks for input/output, invalid configuration, cancellation or error behavior, and persistence where relevant.
6. Confirm the definition appears in the catalog and update [Component Catalog](CONNECTORS.md).

Definitions are discovered from the Engine assembly by `ConnectorRegistry`; there is no separate hand-maintained registration list. Duplicate component type identifiers fail registry initialization.

### Minimal execution shape

The following shows the execution boundary; names and concrete settings belong to the component being implemented:

```csharp
public override async Task<ComponentExecutionResult> ExecuteAsync(
    FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
{
    token.ThrowIfCancellationRequested();

    // Read or transform input here. Use a source action when producing new records.
    var output = input.Copy();
    return new(output, "Component action completed.");
}
```

For a source or transform, use `WorkflowData.From` with a `{ "table": [...] }` payload. For a pass-through control action, copy the input. See [Debug](../Components/System/Debug/DebugConnector.cs), [Read Data](../Components/Tools/ReadData/ReadDataConnector.cs), and [Save Data](../Components/Tools/SaveData/SaveDataConnector.cs).

## Connections, branches, and joins

- A node waits for its incoming dependencies. Only active, matching connections contribute data; conditions inspect in-memory output from this run.
- A single output is identified by its immediate upstream node ID. Control nodes pass data onward. A control node carrying several named inputs preserves the individual source IDs.
- A component receives data only from nodes directly connected to it. At a join, separate envelopes remain separate; single-input consumers report an error if multiple inputs arrive. Connect Data Fiddler to merge or select named branch inputs. Ordinary components have no upstream node selector.
- **Data Fiddler** explicitly merges inputs. With no input selection, it concatenates all arriving records in saved connection order. Selected branch inputs use `node:<node-id>` and are merged in selection order. Explicit file inputs remain available for external or static data.
- Debug pauses, service-start actions, HTTP service startup actions, and other control actions preserve data. Explicit fetch actions replace it with their fetched result. A closed Gate skips downstream nodes.
- Data is run-local; the next run cannot reuse an earlier run's records. Node tests have no upstream data: test a source alone, or run its connected flow to test consumers.

## Component behavior

| Component | Input and output |
| --- | --- |
| Start | Emits an execution trigger; no initial records |
| Data Checker | Validates one selected incoming records envelope, reports a configured error on schema mismatch, then passes data through |
| Create PDF | Writes incoming records as a titled, paginated table PDF to any `path`, then passes them through |
| Excel, ADX, SQL, API | Read their external source; return a records envelope |
| Read Data | Reads a selected JSON records file from the project folder and injects it into the workflow |
| Data Fiddler | Merge selected/all incoming envelopes, then apply ordered row and column operations, including removing columns that are empty in every row and positional range removal |
| Gate | Blank operand means its directly connected workflow input; an explicit path reads a file. Passes input through when open |
| Debug | Prints or pauses, then forwards data |
| Save Data | Requires a single selected input; writes it in the project folder, then forwards it |

## Persistence

Save Data offers create-only, overwrite-existing, and create-or-replace modes. Failed validation and cancelled writes preserve the previous artifact, and temporary files are cleaned up. Concurrent branches cannot save to the same output path; order the saves if replacement is intentional.

HTTP reads disk files. The Data explorer lists saved artifacts; transient workflow records do not appear there. File previews in Gate and Data Fiddler only preview explicit file inputs; workflow inputs are evaluated during a connected run.

## Related guides

[Component Catalog](CONNECTORS.md) · [Data Checker](DATA_CHECKER.md) · [Workspaces and Data](WORKSPACES_AND_DATA.md) · [Architecture](ARCHITECTURE.md)
