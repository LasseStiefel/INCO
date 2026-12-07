# ◇ Operations

> **Purpose:** Package a Windows build and handle the workspace files it relies on.

## Create a publish folder

From the repository root in PowerShell:

```powershell
.\Publish.ps1
```

The script installs frontend dependencies, builds the frontend, then publishes `src/IncoConnector.Desktop` in Release configuration for `win-x64`. By default, the output is framework-dependent: it is smaller and the executable can be opened directly on PCs with both the x64 .NET 8 Desktop Runtime and x64 ASP.NET Core 8 Runtime installed. Use `-SelfContained` to include .NET in the output for PCs without that runtime. Output defaults to `publish`; provide `-OutputPath` to choose another folder. The desktop project copies the built frontend assets, including Monaco, into the publish output.

The publish folder requires the WebView2 Evergreen Runtime on the target device. Use the installer below for prerequisite detection and a Start menu entry.

## Build a Windows installer

On the build machine, install Inno Setup 6.7 or later and the Windows SDK SignTool. Make the release code-signing certificate and its private key available in the signing user's `CurrentUser\My` certificate store. [Inno Setup downloads](https://jrsoftware.org/inno-setup/downloads)

```powershell
.\Build-Installer.ps1 -Version 0.1.0 -CertificateThumbprint $releaseCertificateThumbprint
```

The build publishes a self-contained Windows x64 app and signs the app, setup, and uninstaller. It requires a valid timestamped Authenticode signature on the app and final setup. The resulting `publish\installer\IncoConnector-0.1.0-win-x64-setup.exe` uses the same version as the app. Use `-CompilerPath`, `-SignToolPath`, or `-TimestampUrl` when your build machine uses custom tool locations or a different timestamp service. `-Unsigned` creates a separately named installer for local smoke testing.

Setup installs for the current Windows user, adds **Inco Connector** to Start, and registers the uninstaller in **Settings → Apps → Installed apps**. The app includes .NET. If the WebView2 Evergreen Runtime is missing, setup runs the signed Microsoft bootstrapper, which needs internet access to install the runtime. On an offline PC, install the Evergreen Standalone Runtime before running setup. [Microsoft WebView2 distribution guide](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution)

New installations default to `%LOCALAPPDATA%\IncoConnector\Workspace`. Upgrades reuse the existing installation directory. Uninstall removes the application and its shortcut. Workspace files and separately saved projects stay in their own locations.

Setup checks the installed version before copying files. It accepts upgrades and same-version repairs and stops when a newer version is installed. Previously distributed setup executables predate this check.

## Distribute the downloads

For a portable package, publish into a fresh folder and archive the complete folder contents:

```powershell
.\Publish.ps1 -Version 0.1.3 -SelfContained -OutputPath .\publish\portable\0.1.3
Copy-Item LICENSE .\publish\portable\0.1.3
tar.exe -a -cf publish/IncoConnector-0.1.3-win-x64-portable.zip -C publish/portable/0.1.3 .
```

Attach the setup EXE and its SHA-256 checksum to the release for the source tag. Label unsigned builds clearly. If you also publish a portable ZIP, include its checksum and the matching license notices. See the [Windows download instructions](../README.md#get-started).

## Publish an unsigned preview with GitHub Actions

Run these commands in the INCO release repository after the reviewed source is on `main`. Choose a new version for each release.

```powershell
git switch main
git pull --ff-only
git tag -a v0.1.4 -m "Inco Connector 0.1.4"
git push origin refs/tags/v0.1.4
```

The **Windows release** workflow runs the Windows checks, builds the unsigned installer from the tagged commit, and publishes a GitHub pre-release with the installer and `SHA256SUMS.txt`. A release tag must point to a commit on `main`.

To try the build without publishing, choose **Actions → Windows release → Run workflow**, enter a version, and download the installer from the run's artifacts.

## Prepare a workspace

Keep project folders outside the application publish folder. Back up the .inco file and its project files. Recreate .venv from the requirements embedded in the project. Local variables live in application data, and external databases, models, and programs are managed separately.


See [Workspaces and Data](WORKSPACES_AND_DATA.md) for the full file lifecycle and [Configuration and Security](CONFIGURATION_AND_SECURITY.md) for credential handling.

## Logs and first checks

Use **Run output** for node-level progress/errors and **Logs** for application/run messages. When diagnosing an issue, capture the component name, action, error text, app version/build if known, and whether the problem reproduces in a clean workspace. Remove credentials and sensitive record values before sharing logs.

**Logs → Run history** keeps the last 20 finished runs in the workspace, including trigger, revision, and connector failures. The optional **Keep record previews for this session** setting retains a preview for up to 20 nodes per run while the app is open. Turning it off removes the retained previews. The history file stores run metadata across restarts.

Check the following before escalating:

- The intended workspace is selected and its files have expected modified times.
- The workflow validates and all required connector fields are configured.
- The connector's external endpoint, CLI login, runtime, or model is available.
- The UI build succeeded and the app terminal remains open.

## Known verification limits

The checked-in integration suite uses temporary data. Its documentation states that it does not authenticate to Azure Data Explorer or launch a real Plant Simulation model. A passing local build therefore does not verify production credentials, external network access, or external application compatibility.

## Release checklist

Before distribution, test the signed setup on a clean Windows x64 machine with a standard account and no developer tools. Check the following:

- [ ] Build and relevant automated checks complete on the intended Windows environment.
- [ ] Frontend assets are included in the publish output.
- [ ] Startup and workspace selection work on a clean target machine.
- [ ] With WebView2 absent, setup installs it and the Start menu shortcut launches the app. With WebView2 present, setup skips the prerequisite.
- [ ] Installing a newer version over the previous release keeps the same Start menu entry and installed-app entry. Open a saved project and confirm its workspace files survived.
- [ ] Run a setup built with the downgrade check against a newer installed version. Confirm setup stops and the installed executable keeps its version and hash.
- [ ] Uninstall removes the app and shortcut and preserves workspace data. Confirm Authenticode signatures on the setup, installed application, and installed uninstaller.
- [ ] Required external dependencies and authentication steps are communicated.
- [ ] Documentation and component defaults match the release.
- [ ] Release notes identify notable behavior changes and known limitations.

## Recovery

Stop active runs before restoring files. Restore the backup, verify the project's file locations, and review connector credentials and paths before restarting. Preserve a copy before upgrading and validate the workflow after startup.
