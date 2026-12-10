# ◇ Operations

Package and verify Windows builds from the SimBridge source repository. Published installers, release notes, and tagged builds are available from the [SimBridge releases page](https://github.com/LasseStiefel/SimBridge/releases).

## Create a publish folder

From the repository root in PowerShell:

```powershell
.\Publish.ps1
```

The script installs frontend dependencies, builds the frontend, then publishes `src/SimBridge.Desktop` in Release configuration for `win-x64`. By default, the output is framework-dependent: it is smaller and the executable can be opened directly on PCs with both the x64 .NET 10 Desktop Runtime and x64 ASP.NET Core 10 Runtime installed. Use `-SelfContained` to include .NET in the output for PCs without that runtime. Output defaults to `publish`; provide `-OutputPath` to choose another folder. The desktop project copies the built frontend assets, including Monaco, into the publish output.

The publish folder requires the WebView2 Evergreen Runtime on the target device. Use the installer below for prerequisite detection and a Start menu entry. The publish script includes the GPL license, the frontend notices under `wwwroot`, and the .NET and component notices under `licenses`.

## Build a Windows installer

On the build machine, install Inno Setup 6.7 or later and the Windows SDK SignTool. Make the release code-signing certificate and its private key available in the signing user's `CurrentUser\My` certificate store. [Inno Setup downloads](https://jrsoftware.org/inno-setup/downloads)

```powershell
.\Build-Installer.ps1 -Version 0.1.0 -CertificateThumbprint $releaseCertificateThumbprint
```

The build publishes a self-contained Windows x64 app and signs the app, setup, and uninstaller. It requires a valid timestamped Authenticode signature on the app and final setup. The resulting `publish\installer\SimBridge-0.1.0-win-x64-setup.exe` uses the same version as the app. Use `-CompilerPath`, `-SignToolPath`, or `-TimestampUrl` when your build machine uses custom tool locations or a different timestamp service. For local smoke testing, replace `-CertificateThumbprint $releaseCertificateThumbprint` with `-Unsigned`. This produces a setup filename ending in `-unsigned.exe`.

Setup installs for the current Windows user, adds **SimBridge** to Start, and registers the uninstaller in **Settings → Apps → Installed apps**. The app includes .NET. If the WebView2 Evergreen Runtime is missing, setup runs the signed Microsoft bootstrapper, which needs internet access to install the runtime. On an offline PC, install the Evergreen Standalone Runtime before running setup. [Microsoft WebView2 distribution guide](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution)

New installations default to `%LOCALAPPDATA%\SimBridge\Workspace`. Upgrades reuse the existing installation directory. Uninstall removes the application and its shortcut. Workspace files and separately saved projects stay in their own locations.

Setup checks the installed version before copying files. It accepts upgrades and same-version repairs and stops when a newer version is installed.

## In-app Windows updates

The installed desktop app checks the official SimBridge GitHub repository for its latest stable release after startup. GitHub excludes drafts and prereleases from that endpoint. A private repository is unreachable to this anonymous check. Portable builds use the release downloads page.

Publish the signed Windows x64 setup EXE as `SimBridge-<version>-win-x64-setup.exe`. The app uses the asset's SHA-256 digest from GitHub Releases and verifies Windows Authenticode trust and the signing certificate against the current installation. Install the first updater-enabled release manually. For a signing certificate change, install the first build signed with the replacement certificate manually.

When a user accepts an update, SimBridge verifies the download and uses the normal close flow. Finish any active workflow before updating. Setup waits for the desktop process to exit, upgrades the existing installation, and launches SimBridge after installation succeeds.

## Package and hand off a release

For a portable package, publish into a fresh folder and archive the complete folder contents:

```powershell
$version = '0.1.0' # Replace with the intended build version.
.\Publish.ps1 -Version $version -SelfContained -OutputPath ".\publish\portable\$version"
tar.exe -a -cf "publish/SimBridge-${version}-win-x64-portable.zip" -C "publish/portable/$version" .
```

Build distributed artifacts from the same reviewed Git commit. Publish the release from the official SimBridge repository. Its **Windows release** workflow packages an unsigned installer and SHA-256 checksum. A version tag on its `main` branch publishes a prerelease, and a manual run produces build artifacts for verification. Check the release workflow and artifact names in that repository before tagging.

Include a SHA-256 checksum for each distributed binary and make the corresponding source available to the same recipients. If providing a source ZIP, archive the exact build commit with `git archive` and confirm it contains the vendored source and build and installation scripts. Link it beside the binary downloads. See the [Windows download instructions](../README.md#download-and-run-on-windows-x64).

## Prepare a workspace

Keep project folders outside the application publish folder. Back up the .inco file and its project files. Recreate .venv from the requirements embedded in the project. Local variables live in application data, and external databases, models, and programs are managed separately.


See [Workspaces and Data](WORKSPACES_AND_DATA.md) for the full file lifecycle and [Configuration and Security](CONFIGURATION_AND_SECURITY.md) for credential handling.

## Logs and first checks

Use **Run output** for node-level progress/errors and **Logs** for application/run messages. When diagnosing an issue, capture the component name, action, error text, app version/build if known, and whether the problem reproduces in a clean workspace. Remove credentials and sensitive record values before sharing logs.

**Logs → Run history** keeps the last 20 finished runs in application data, including trigger, revision, and connector failures. The optional **Keep record previews for this session** setting retains a preview for up to 20 nodes per run while the app is open. Turning it off removes the retained previews. The history file stores run metadata across restarts.

Check the following before escalating:

- The intended workspace is selected and its files have expected modified times.
- The workflow validates and all required connector fields are configured.
- The connector's external endpoint, CLI login, runtime, or model is available.
- The UI build succeeded and the app terminal remains open.

## Known verification limits

The checked-in integration suite uses temporary data and a simulated Plant Simulation runtime. Plant Simulation has also been manually tested successfully with a licensed installation and a real model. Automated checks do not authenticate to Azure Data Explorer. Verify production credentials, external network access, and compatibility with the target applications when preparing a deployment.

## Release checklist

Before distribution, test the signed setup on a clean Windows x64 machine with a standard account and no developer tools. Check the following:

- [ ] Build and relevant automated checks complete on the intended Windows environment.
- [ ] Frontend assets are included in the publish output.
- [ ] Both artifacts contain the application license and the notices for their bundled components.
- [ ] The release links to the corresponding source for the commit used to build both artifacts.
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
