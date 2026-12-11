<p align="center">
<img src="docs/assets/simbridge.png" alt="SimBridge" width="640">
</p>

# SimBridge

**Build and run data and simulation workflows visually on Windows x64.** Combine connectors and processing steps to bring data into a workflow, transform records, route them through conditions, and send results to other systems. Available integrations include, for example, spreadsheets, databases, REST and SOAP APIs, Python and TypeScript scripts, external programs, and Siemens Plant Simulation models. Configure each step and inspect its inputs, outputs, and run results in one local desktop app.

[Windows downloads](https://github.com/LasseStiefel/SimBridge/releases) · [User guide](docs/USER_GUIDE.md) · [Connector support matrix](docs/SUPPORT_MATRIX.md)

## Get started

1. Download the Windows x64 setup from [Releases](https://github.com/LasseStiefel/SimBridge/releases), then launch **SimBridge** from the Start menu. Setup includes .NET and checks for WebView2.
2. Download an example project from [examples](https://github.com/LasseStiefel/SimBridge/tree/main/examples). Open the `.inco` file in the project folder from SimBridge, select `Trust Workflow`  and get familiar with the application.
3. Save your own workflow as an `.inco` project. Relative file paths resolve beside the project file. The project embeds its Python requirements, and Python uses a project-local `.venv`.

The first Windows installer is **unsigned**. Windows may show a SmartScreen warning or block installation under stricter device policies.

## What you can build

- Read records from Excel, SQL, Azure Data Explorer, and REST or SOAP APIs.
- Transform, join, and validate records. Route them through **Branch**, including a **File exists** condition.
- Run Python, TypeScript, external programs, and Plant Simulation models.
- Pass records between nodes in memory, then explicitly save a JSON table or create a PDF.

This example workflow imports order data from an enterprise information system web service, filters the data, runs a plant simulation optimization model and if the optimization result differs from the previous result, creates a PDF report.
<p align="center">
<img src="docs/assets/SimBridgePilotWorkflow.png" alt="SimBridge" width="800">
</p>

Optional integrations have their own runtime and credential requirements. See the [component catalog](docs/CONNECTORS.md) and [support matrix](docs/SUPPORT_MATRIX.md).

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), [Node.js 24](https://nodejs.org/en/download), and [WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/). From the repository root in PowerShell:

```powershell
.\Start.ps1
```

The launcher restores frontend dependencies, builds the UI, and starts the desktop application. Use `.\Start.ps1 -Browser` to run the local API and open the session URL in a browser. Treat that URL as private.

From the repository root in PowerShell run:

```powershell
.\Publish.ps1
```
This builds an executable on you machine.

## Project and community

- [Workspaces and data](docs/WORKSPACES_AND_DATA.md) explains project files, paths, and recovery.
- [Architecture](docs/ARCHITECTURE.md) covers the React frontend, local .NET API, and WebView2 host.
- [Development](docs/DEVELOPMENT.md) covers local builds, tests, and debugging.
- [Component standard](docs/COMPONENT_STANDARD.md) covers node implementations and their shared data contract.
<!-- - [Data Checker](docs/DATA_CHECKER.md) covers schema validation. -->
- [Configuration and security](docs/CONFIGURATION_AND_SECURITY.md) covers credentials, project trust, and the local API.
- [Operations](docs/OPERATIONS.md) covers local packaging and release handoff.
<!--- [Contributing](CONTRIBUTING.md) explains how to work on the project. -->
<!--- [Security](SECURITY.md) explains how to report a vulnerability privately. -->

Distributed under the [GNU General Public License, version 3](LICENSE).
