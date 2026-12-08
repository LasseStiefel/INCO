<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/simbridge-dark-mode.png">
  <img src="docs/assets/simbridge.png" alt="SimBridge" width="640">
</picture>

# SimBridge

**A visual workflow editor for data and simulation on Windows x64.** Connect spreadsheets, databases, APIs, scripts, and Plant Simulation models. Transform records, route them through conditions, and inspect each run in a local desktop app.

[Windows downloads](https://github.com/LasseStiefel/SimBridge/releases) · [User guide](docs/USER_GUIDE.md) · [Connector support matrix](docs/SUPPORT_MATRIX.md)

## Get started

This is the SimBridge source repository. Tagged Windows releases are available from the [SimBridge releases page](https://github.com/LasseStiefel/SimBridge/releases).

### Download and run on Windows x64

Open [Releases](https://github.com/LasseStiefel/SimBridge/releases) and expand **Assets** for the version you want. Run the setup EXE, then open the app from Start. Setup includes .NET and checks for WebView2. For a portable ZIP, when provided, extract the full archive before launching the desktop executable.

Unsigned previews can trigger SmartScreen or be blocked by managed device policies. If the release provides `SHA256SUMS.txt`, compare the listed checksum with the output of `Get-FileHash -Algorithm SHA256 <installer-path>`.

### Run a workflow from this checkout

After building from source, choose **Start with a blank workflow** if prompted. Add **Start** and an **Excel workbook** node, connect them, and configure the workbook in the node inspector. Save as an `.inco` project and select the play button on Start. **Run output** shows progress and errors. Add **Save Data** to write records to a JSON file.

## What you can build

- Read records from Excel, SQL, Azure Data Explorer, and REST or SOAP APIs.
- Transform, join, and validate records. Route them through **Branch**, including a **File exists** condition.
- Run Python, TypeScript, external programs, and Plant Simulation models.
- Pass records between nodes in memory, then explicitly save a JSON table or create a PDF.

Optional integrations have their own runtime and credential requirements. See the [component catalog](docs/CONNECTORS.md) and [support matrix](docs/SUPPORT_MATRIX.md).

## Build from source

Install the [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0), [Node.js 24](https://nodejs.org/en/download), and [WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/). From the repository root in PowerShell:

```powershell
.\Start.ps1
```

The launcher restores frontend dependencies, builds the UI, and starts the desktop application. Use `.\Start.ps1 -Browser` to run the local API and open the session URL in a browser. Treat that URL as private.

Use `.\Start.ps1 -Workspace C:\SimBridgeWorkspace` to choose a workspace for drafts and JSON workflows.

## Project and community

- [Workspaces and data](docs/WORKSPACES_AND_DATA.md) explains project files, paths, and recovery.
- [Architecture](docs/ARCHITECTURE.md) covers the React frontend, local .NET API, and WebView2 host.
- [Development](docs/DEVELOPMENT.md) covers local builds, tests, and debugging.
- [Component standard](docs/COMPONENT_STANDARD.md) covers node implementations and their shared data contract.
- [Data Checker](docs/DATA_CHECKER.md) covers schema validation.
- [Configuration and security](docs/CONFIGURATION_AND_SECURITY.md) covers credentials, project trust, and the local API.
- [Operations](docs/OPERATIONS.md) covers local packaging and release handoff.
- [Contributing](CONTRIBUTING.md) explains how to work on the project.
- [Security](SECURITY.md) explains how to report a vulnerability privately.

Distributed under the [GNU General Public License, version 3](LICENSE).
