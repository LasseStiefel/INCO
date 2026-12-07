# ◇ Architecture

> **Purpose:** Trace startup, workflow execution, and the responsibilities of the main code areas.

## System view

```mermaid
flowchart LR
  User[User] --> Desktop[Windows desktop host<br/>WebView2]
  Desktop --> Api[Local ASP.NET Core API]
  Browser[Optional browser tab] --> Api
  Api --> Frontend[Built React UI]
  Api --> App[Application services]
  App --> Engine[Workflow and connector engine]
  Engine --> Components[Connector implementations]
  Engine --> Workspace[(Workspace files)]
  Components --> External[Databases, Python,<br/>and external programs]
```

The desktop host starts the local API and opens its launch URL in WebView2. The API serves the built frontend and exposes workflow, run, service, data, and environment endpoints. Browser mode uses the same local API, with the session URL printed by the launcher. The API binds to `127.0.0.1` on an available port.

## Repository responsibilities

| Area | Responsibility |
| --- | --- |
| `frontend/` | React/TypeScript editor and application pages; Vite build and Vitest/Playwright tests |
| `src/IncoConnector.Desktop/` | Windows WPF host, WebView2 setup, and native file dialogs |
| `src/IncoConnector.Api/` | ASP.NET Core local API, static frontend hosting, Python environment service, recurring Start scheduling |
| `src/IncoConnector.Application/` | Workflow document/repository, run coordination, start-trigger selection |
| `src/IncoConnector.Engine/` | Shared compilation unit that includes the root `Core/`, `Models/`, `Components/`, `Flow/`, and `Persistence/` source |
| `Components/` | Connector definitions, settings, and runtime implementations |
| `Flow/` and `Models/` | Graph validation/execution and workflow/data models |
| `Persistence/` | JSON file storage and record-envelope validation |
| `tests/IntegrationTests/` | .NET integration checks for selected runtime behavior |

The Engine project includes the shared top-level source files rather than duplicating them under `src/`. When changing project boundaries, update this map and diagram.

## Startup path

1. `Start.ps1` optionally sets `INCO_WORKSPACE`, ensures frontend dependencies are available, builds the Vite app, then starts either the desktop project or API project.
2. The desktop project initializes WebView2 and starts the API host. Browser mode starts the API directly.
3. `LocalApi.StartAsync` chooses the published `wwwroot` or development `frontend/dist`, creates a random session token, binds loopback, and registers application services.
4. The UI uses the launch URL and session header to call the local API.

`Publish.ps1` builds the frontend and publishes the desktop project; the desktop project copies the frontend build into its output.

## Workflow and data path

The saved workflow document contains graph nodes, connections, and component instances/settings. `WorkflowRepository` loads, validates, and saves the document. `RunCoordinator` snapshots and coordinates a run; `WorkflowGraphService` builds the executable graph and `FlowExecutor` invokes component actions. Definitions in `ConnectorRegistry` supply catalog metadata and create component instances.

Components receive a `WorkflowData` input and return a result. Data is associated with upstream nodes, copied across branches to isolate mutable JSON, and kept in memory for the active run. Joins preserve separate inputs until a component explicitly selects or merges them. File output is an explicit component action, such as **Save Data**. A new run does not inherit the previous run's records.

Most record sources and transforms use a JSON object with a `records` property. A single record object is accepted in places where documented by the component contract. Type conversions vary by source; see [Component Standard](COMPONENT_STANDARD.md).

## External boundaries

Connector behavior may cross into SQL databases, Azure Data Explorer, Python processes, Plant Simulation, or another program. Requirements and authentication are connector-specific. The local application API binds to loopback. See [Configuration and Security](CONFIGURATION_AND_SECURITY.md).

## Further reading

[Workspaces and Data](WORKSPACES_AND_DATA.md) · [Component Catalog](CONNECTORS.md) · [Development](DEVELOPMENT.md)
