<p align="center">
  <img src="docs/assets/simbridge.png" alt="SimBridge" width="640">
</p>

<h1 align="center">Inco Connector</h1>

**A visual workflow editor for data and simulation on Windows x64.** Connect spreadsheets, databases, APIs, scripts, and Plant Simulation models. Transform records, route them through conditions, and inspect each run in a local desktop app.

[Windows downloads](https://github.com/LasseStiefel/INCO/releases) · [User guide](docs/USER_GUIDE.md) · [Connector support matrix](docs/SUPPORT_MATRIX.md)

## Get started

1. Download the Windows x64 setup from [Releases](https://github.com/LasseStiefel/INCO/releases), then launch **Inco Connector** from the Start menu. Setup includes .NET and checks for WebView2.
2. Select **Try an example** and start **Copy sample orders**. Open **Data** to see the synthetic input and the saved result.
3. Save your own workflow as an `.inco` project. Relative file paths resolve beside the project file. The project embeds its Python requirements, and Python uses a project-local `.venv`.

The first Windows installer is **unsigned**. Windows may show a SmartScreen warning or block installation under stricter device policies. The release includes a SHA-256 checksum for verifying the download. [Microsoft SmartScreen guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)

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

See the [development guide](docs/DEVELOPMENT.md) for tests and the [operations guide](docs/OPERATIONS.md) for building the installer.

## Project and community

- [Workspaces and data](docs/WORKSPACES_AND_DATA.md) explains project files, paths, and recovery.
- [Architecture](docs/ARCHITECTURE.md) covers the React frontend, local .NET API, and WebView2 host.
- [Contributing](CONTRIBUTING.md) explains how to work on the project.
- [Security](SECURITY.md) explains how to report a vulnerability privately.

Distributed under the [GNU General Public License, version 3](LICENSE).
