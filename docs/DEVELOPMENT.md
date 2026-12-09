# ◇ Development Guide

> **Purpose:** Build the app, run the checks, and make changes that fit the existing architecture.

## Prerequisites

- Windows for the desktop host and native file dialogs.
- .NET 10 SDK, Node.js 24/npm, and WebView2 Runtime.
- Network access to restore NuGet/npm packages on a clean setup.
- Connector-specific programs only when working on those integrations.

## Build and run

From the repository root in PowerShell:

```powershell
npm.cmd --prefix frontend ci
npm.cmd --prefix frontend run build
dotnet build src/SimBridge.Desktop
dotnet run --project src/SimBridge.Desktop
```

For browser mode, run `dotnet run --project src/SimBridge.Api` after building the frontend and open the URL printed in the terminal. `.\Start.ps1` automates dependency setup, frontend build, and launch.

## Checks

```powershell
npm.cmd --prefix frontend test
dotnet build src/SimBridge.Desktop
dotnet run --project tests/IntegrationTests
```

For the browser suite, leave the Vite server running in one terminal and run Playwright from another:

```powershell
# Terminal 1
npm.cmd --prefix frontend run dev -- --port 5178 --strictPort

# Terminal 2
npm.cmd --prefix frontend run test:e2e
```

The Playwright configuration uses Microsoft Edge by default. Set `SIMBRIDGE_TEST_BROWSER` to an installed Playwright browser channel if needed. The browser specs use mocked API responses.

The frontend unit tests use Vitest; browser automation uses Playwright. The integration checks use isolated temporary data and exercise selected workflow/runtime cases. The automated suite uses a simulated Plant Simulation runtime and does not authenticate to ADX. Plant Simulation has also been manually tested successfully with a licensed installation and a real model. Other connector tests may need their external runtime or credentials to be exercised fully.

## Find the right code

Start with [Architecture](ARCHITECTURE.md). The connector library is assembled from root-level source folders into `SimBridge.Engine`. UI pages live under `frontend/src`; API route wiring lives in `src/SimBridge.Api/LocalApi.cs`; component metadata and execution live under `Components/`.

To add a component, read [Component Standard](COMPONENT_STANDARD.md). To change workspace paths or records persistence, read [Workspaces and Data](WORKSPACES_AND_DATA.md) and inspect `Core/AppPaths.cs` and `Persistence/JsonStore.cs`.

## Python environment

Open **Settings → Project → Python environment** to create or recreate `.venv` next to the saved `.inco` file, install the project's embedded requirements, and run environment commands. Python connector scripts run with the environment interpreter and receive configured system variables. Recreate the environment on a new machine rather than relying on a copied virtual environment.

## Change workflow

1. Identify the owning layer and existing pattern before editing.
2. Keep connector behavior in its component; keep shared runtime behavior in infrastructure/flow code.
3. Add or update focused tests alongside changed behavior. The repository has frontend unit/e2e checks and .NET integration checks.
4. Build the affected project and run relevant checks. If a check depends on a real service, record that limitation clearly.
5. Update the guide when behavior, defaults, fields, actions, paths, setup, or requirements change.

No contribution-specific branch naming or review policy is defined in this repository; follow the conventions of the repository host/team if applicable.

## Troubleshooting a local build

- **Frontend assets missing:** run `npm.cmd --prefix frontend ci` then `npm.cmd --prefix frontend run build`.
- **.NET SDK not found when starting:** install the .NET 10 SDK or newer. `Start.ps1` checks `dotnet` on `PATH`, `DOTNET_ROOT`, and the standard per-user .NET installation.
- **Desktop window does not start:** verify Windows and WebView2 Runtime installation.
- **NuGet restore fails:** verify network access and .NET SDK installation.
- **Python node cannot start:** save the project, create `.venv` from Settings, then install the project requirements.
- **Wrong files appear:** confirm `-Workspace` / `SIMBRIDGE_WORKSPACE` and the active project folder and its contents.

## Related guides

[Architecture](ARCHITECTURE.md) · [Component Standard](COMPONENT_STANDARD.md) · [Configuration and Security](CONFIGURATION_AND_SECURITY.md)
