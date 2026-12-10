using System.IO;
using System.Net.Http;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using SimBridge.Api;
using SimBridge.Application;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace SimBridge.Desktop;

public partial class App : System.Windows.Application
{
    private LocalHost? host;
    private bool closed;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Keep the dispatcher alive when a recovery dialog is the first window.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            if (e.Args is ["--workspace", var workspace])
                Environment.SetEnvironmentVariable("SIMBRIDGE_WORKSPACE", workspace);
            var repository = RestoreWorkspace();
            if (repository is null)
            {
                Shutdown(1);
                return;
            }
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.UserDirectory, "WebView2"));
            host = await LocalApi.StartAsync(workflowRepository: repository);
            var view = new WebView2();
            var window = new Window { Title = "SimBridge", Width = 1500, Height = 920, MinWidth = 1000, MinHeight = 650, Content = view };
            using (var logo = typeof(App).Assembly.GetManifestResourceStream("SimBridge.NetworkLogo.png"))
            {
                if (logo is not null)
                    window.Icon = BitmapFrame.Create(logo, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            RestoreWindowLayout(window);
            MainWindow = window;
            window.Show();
            await view.EnsureCoreWebView2Async(environment);
            var origin = new Uri(host.LaunchUrl).GetLeftPart(UriPartial.Authority);
            view.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            view.CoreWebView2.NewWindowRequested += async (_, args) =>
            {
                if (args.IsUserInitiated && args.Uri == "https://github.com/LasseStiefel/SimBridge/releases")
                {
                    args.Handled = true;
                    try { Process.Start(new ProcessStartInfo(args.Uri) { UseShellExecute = true }); }
                    catch (System.ComponentModel.Win32Exception ex) { MessageBox.Show(window, ex.Message, "Open releases page"); }
                    return;
                }
                var viewerUrl = origin + "/?view=workflow-data";
                if (!args.IsUserInitiated || !string.Equals(args.Uri, viewerUrl, StringComparison.Ordinal))
                {
                    args.Handled = true;
                    return;
                }

                var deferral = args.GetDeferral();
                var viewer = new WebView2();
                var viewerWindow = new Window
                {
                    Owner = window,
                    Title = "SimBridge · Workflow data",
                    Width = 960,
                    Height = 720,
                    MinWidth = 410,
                    MinHeight = 320,
                    Content = viewer
                };
                viewerWindow.Closed += (_, _) => viewer.Dispose();
                try
                {
                    viewerWindow.Show();
                    await viewer.EnsureCoreWebView2Async(environment);
                    viewer.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                    viewer.CoreWebView2.NavigationStarting += (_, navigation) =>
                        navigation.Cancel = !string.Equals(navigation.Uri, viewerUrl, StringComparison.Ordinal);
                    viewer.CoreWebView2.NewWindowRequested += (_, request) => request.Handled = true;
                    viewer.CoreWebView2.WindowCloseRequested += (_, _) => viewerWindow.Close();
                    args.NewWindow = viewer.CoreWebView2;
                }
                catch (Exception ex)
                {
                    args.Handled = true;
                    viewerWindow.Close();
                    MessageBox.Show(window, "Could not open workflow data.\n\n" + ex.Message, "Workflow data");
                }
                finally
                {
                    deferral.Complete();
                }
            };
            view.CoreWebView2.DocumentTitleChanged += (_, _) =>
            {
                var title = view.CoreWebView2.DocumentTitle;
                if (!string.IsNullOrWhiteSpace(title)) window.Title = title;
            };
            view.CoreWebView2.NavigationStarting += (_, args) => { if (!args.Uri.StartsWith(origin + "/", StringComparison.Ordinal)) args.Cancel = true; };
            string? closeRequestId = null;
            TaskCompletionSource<bool>? closeResponse = null;
            (string Installer, DesktopUpdate.Release Release)? pendingUpdate = null;
            var updateLifetime = new CancellationTokenSource();
            var updateCheck = Task.CompletedTask;
            window.Closed += async (_, _) =>
            {
                updateLifetime.Cancel();
                await updateCheck;
                updateLifetime.Dispose();
            };
            view.CoreWebView2.ProcessFailed += (_, _) => closeResponse?.TrySetResult(false);
            view.CoreWebView2.WebMessageReceived += (_, args) =>
            {
                if (!args.Source.StartsWith(origin + "/", StringComparison.Ordinal)) return;
                try
                {
                    using var message = JsonDocument.Parse(args.WebMessageAsJson);
                    var root = message.RootElement;
                    var type = root.GetProperty("type").GetString();
                    if (type == "closeConfirmation")
                    {
                        if (closeResponse is not null &&
                            root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String &&
                            id.GetString() == closeRequestId &&
                            root.TryGetProperty("discard", out var discard) && discard.ValueKind is JsonValueKind.True or JsonValueKind.False)
                            closeResponse.TrySetResult(discard.GetBoolean());
                        return;
                    }
                    if (type == "resetWindowLayout")
                    {
                        RestoreWindowLayout(window, reset: true);
                        return;
                    }
                    if (type == "openProjectFolder")
                    {
                        Process.Start(new ProcessStartInfo(repository.ProjectFolder) { UseShellExecute = true });
                        return;
                    }
                    if (type == "chooseWorkspace")
                    {
                        var folder = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = repository.ProjectFolder };
                        if (folder.ShowDialog(window) == true) StartWorkspace(folder.FolderName);
                        return;
                    }
                    string? file;
                    if (type == "pickFile")
                    {
                        var picker = new Microsoft.Win32.OpenFileDialog { InitialDirectory = repository.ProjectFolder, CheckFileExists = true, Filter = "All files (*.*)|*.*" };
                        file = picker.ShowDialog(window) == true ? picker.FileName : null;
                    }
                    else if (type == "pickSaveFile")
                    {
                        var picker = new Microsoft.Win32.SaveFileDialog
                        {
                            AddExtension = true,
                            DefaultExt = ".pdf",
                            InitialDirectory = repository.ProjectFolder,
                            Filter = "PDF files (*.pdf)|*.pdf|All files (*.*)|*.*",
                            FileName = root.TryGetProperty("fileName", out var fileName) ? Path.GetFileName(fileName.GetString()) : "workflow_report.pdf"
                        };
                        file = picker.ShowDialog(window) == true ? picker.FileName : null;
                    }
                    else if (type == "pickProjectOpen")
                    {
                        file = PickProject(repository.ProjectFolder, window);
                    }
                    else if (type == "pickProjectSave")
                    {
                        var picker = new Microsoft.Win32.SaveFileDialog
                        {
                            Title = "Save in your project folder",
                            InitialDirectory = repository.ProjectFolder,
                            AddExtension = true,
                            DefaultExt = ".inco",
                            Filter = "SimBridge projects (*.inco)|*.inco",
                            FileName = "workflow.inco"
                        };
                        file = picker.ShowDialog(window) == true ? picker.FileName : null;
                    }
                    else return;
                    view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "filePicked", id = root.GetProperty("id").GetString(), path = file }));
                }
                catch (JsonException) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                {
                    MessageBox.Show(window, ex.Message, "Could not open location");
                }
            };
            window.Closing += async (_, args) =>
            {
                if (closed) return;
                args.Cancel = true;
                if (closeResponse is not null) return;
                closeRequestId = Guid.NewGuid().ToString("N");
                var response = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                closeResponse = response;
                try
                {
                    if (view.CoreWebView2 is not null)
                    {
                        var id = JsonSerializer.Serialize(closeRequestId);
                        var prompt = await view.ExecuteScriptAsync($"window.simbridgeConfirmClose?.({id}) ?? false");
                        if (prompt == "true" && !await response.Task) return;
                    }
                    var runs = host.App.Services.GetService(typeof(RunCoordinator)) as RunCoordinator;
                    if (pendingUpdate is not null && runs?.IsRunning == true)
                    {
                        MessageBox.Show(window, "Finish the running workflow before installing the update.", "SimBridge update");
                        return;
                    }
                    if (runs?.IsRunning == true && MessageBox.Show(window, "Cancel the running workflow and close?", "Workflow running", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    SaveWindowLayout(window);
                    if (pendingUpdate is { } update)
                    {
                        try { DesktopUpdate.StartInstaller(update.Installer, update.Release); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                            System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException)
                        {
                            MessageBox.Show(window, ex.Message, "SimBridge update failed");
                            return;
                        }
                    }
                    window.IsEnabled = false;
                    if (runs is not null) await runs.DisposeAsync();
                    await host.App.StopAsync();
                    closed = true;
                    window.Close();
                }
                finally
                {
                    closeRequestId = null;
                    closeResponse = null;
                    if (!closed && pendingUpdate is { } deferred)
                    {
                        DesktopUpdate.DeleteDownload(deferred.Installer);
                        pendingUpdate = null;
                    }
                }
            };
            view.Source = new Uri(host.LaunchUrl);
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            updateCheck = CheckForUpdateAsync();

            async Task CheckForUpdateAsync()
            {
                DesktopUpdate.Release? release;
                try { release = await DesktopUpdate.CheckAsync(updateLifetime.Token); }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or
                    UnauthorizedAccessException or OperationCanceledException or KeyNotFoundException or InvalidOperationException)
                {
                    Debug.WriteLine($"SimBridge update check: {ex.Message}");
                    return;
                }

                if (release is null || updateLifetime.IsCancellationRequested || closeResponse is not null) return;
                if (!ConfirmUpdate(window, release.Version)) return;

                try
                {
                    using var download = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
                    download.CancelAfter(TimeSpan.FromMinutes(10));
                    var installer = await DesktopUpdate.DownloadAsync(release, download.Token);
                    if (updateLifetime.IsCancellationRequested || closeResponse is not null)
                    {
                        DesktopUpdate.DeleteDownload(installer);
                        return;
                    }
                    pendingUpdate = (installer, release);
                    window.Close();
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or
                    OperationCanceledException or System.Security.Cryptography.CryptographicException)
                {
                    if (!updateLifetime.IsCancellationRequested)
                        MessageBox.Show(window, ex.Message, "SimBridge update failed");
                }
            }
        }
        catch (Exception ex)
        {
            var missingRuntime = ex is WebView2RuntimeNotFoundException;
            StartupIssueDialog.Show(
                missingRuntime ? "Microsoft Edge WebView2 Runtime is missing" : "SimBridge could not start",
                missingRuntime ? "Install the Microsoft Edge WebView2 Evergreen Runtime and launch SimBridge again."
                    : "Use the diagnostic details below when reporting this startup failure.", ex, owner: MainWindow);
            try
            {
                if (host is not null)
                {
                    await host.App.StopAsync();
                    await host.App.DisposeAsync();
                }
            }
            finally
            {
                closed = true;
                Shutdown(1);
            }
        }
    }

    private static bool ConfirmUpdate(Window owner, Version version)
    {
        var dialog = new Window
        {
            Owner = owner, Title = "SimBridge update", ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var content = new System.Windows.Controls.StackPanel { Margin = new Thickness(24) };
        content.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = $"SimBridge {version} is available. Install it and restart SimBridge?",
        });
        var buttons = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0),
        };
        var later = new System.Windows.Controls.Button { Content = "Later", IsCancel = true, Padding = new Thickness(12, 4, 12, 4) };
        var install = new System.Windows.Controls.Button
        {
            Content = "Install and restart", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4),
        };
        install.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(later);
        buttons.Children.Add(install);
        content.Children.Add(buttons);
        dialog.Content = content;
        return dialog.ShowDialog() == true;
    }

    private sealed record WindowLayout(double Left, double Top, double Width, double Height, bool Maximized);
    private static string LayoutPath => Path.Combine(AppPaths.UserDirectory, "window-layout.json");

    private static void RestoreWindowLayout(Window window, bool reset = false)
    {
        WindowLayout? layout = null;
        try
        {
            if (!reset && File.Exists(LayoutPath)) layout = JsonSerializer.Deserialize<WindowLayout>(File.ReadAllText(LayoutPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        var work = SystemParameters.WorkArea;
        window.WindowState = WindowState.Normal;
        var width = Math.Clamp(layout?.Width ?? 1500, window.MinWidth, Math.Max(window.MinWidth, SystemParameters.VirtualScreenWidth));
        var height = Math.Clamp(layout?.Height ?? 920, window.MinHeight, Math.Max(window.MinHeight, SystemParameters.VirtualScreenHeight));
        var left = layout?.Left ?? work.Left;
        var top = layout?.Top ?? work.Top;
        var desktop = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!desktop.Contains(new Rect(left, top, width, height)) || !HasMonitor(left + width / 2, top + 16))
        {
            width = Math.Min(width, Math.Max(work.Width, window.MinWidth));
            height = Math.Min(height, Math.Max(work.Height, window.MinHeight));
            left = work.Left;
            top = work.Top;
        }
        window.Left = left;
        window.Top = top;
        window.Width = width;
        window.Height = height;
        if (layout?.Maximized == true) window.WindowState = WindowState.Maximized;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct MonitorPoint(int x, int y)
    {
        public readonly int X = x;
        public readonly int Y = y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(MonitorPoint point, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    private static bool HasMonitor(double x, double y)
    {
        var scale = GetDpiForSystem() / 96d;
        return MonitorFromPoint(new MonitorPoint((int)Math.Round(x * scale), (int)Math.Round(y * scale)), 0) != IntPtr.Zero;
    }

    private static void SaveWindowLayout(Window window)
    {
        var bounds = window.RestoreBounds;
        if (bounds.IsEmpty) return;
        try
        {
            Directory.CreateDirectory(AppPaths.UserDirectory);
            File.WriteAllText(LayoutPath, JsonSerializer.Serialize(
                new WindowLayout(bounds.Left, bounds.Top, bounds.Width, bounds.Height, window.WindowState == WindowState.Maximized)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static WorkflowRepository? RestoreWorkspace()
    {
        string workspace;
        try
        {
            workspace = AppPaths.BaseDirectory;
            Directory.CreateDirectory(workspace);
            CheckWritable(workspace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TypeInitializationException or ArgumentException)
        {
            var choice = StartupIssueDialog.Show("Workspace folder is unavailable",
                "Choose a workspace folder that you can write to.", ex, firstAction: "Choose workspace folder");
            if (choice == StartupChoice.First)
            {
                var picker = new Microsoft.Win32.OpenFolderDialog();
                if (picker.ShowDialog() == true) StartWorkspace(picker.FolderName);
            }
            return null;
        }

        try
        {
            return new WorkflowRepository(workspace, AppPaths.UserDirectory);
        }
        catch (ProjectRestoreException ex)
        {
            var recovery = WorkflowRepository.OpenForRecovery(workspace, AppPaths.UserDirectory);
            Exception problem = ex;
            var description = $"Could not load {ex.SourcePath}. Choose a different project or start with an empty workspace.";
            while (true)
            {
                var choice = StartupIssueDialog.Show("Could not restore the project", description, problem,
                    firstAction: "Choose another project", secondAction: "Open a blank workspace");
                if (choice == StartupChoice.Close) return null;
                try
                {
                    if (choice == StartupChoice.Second)
                    {
                        recovery.RecoverBlank();
                        return recovery;
                    }

                    var path = PickProject(Path.GetDirectoryName(ex.SourcePath) ?? workspace);
                    if (path is null) continue;
                    recovery.Open(path);
                    return recovery;
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or
                    JsonException or InvalidDataException or InvalidOperationException or ArgumentException)
                {
                    problem = failure;
                    description = "Recovery could not finish. Choose a different project or try opening a blank workspace.";
                }
            }
        }
    }

    private static void CheckWritable(string directory)
    {
        using var probe = new FileStream(Path.Combine(directory, $".simbridge-write-check-{Guid.NewGuid():N}"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose);
    }

    private static string? PickProject(string initialDirectory, Window? owner = null)
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            InitialDirectory = initialDirectory,
            CheckFileExists = true,
            Filter = "SimBridge projects (*.inco)|*.inco|Workflow JSON (*.json)|*.json"
        };
        return (owner is null ? picker.ShowDialog() : picker.ShowDialog(owner)) == true ? picker.FileName : null;
    }

    private static void StartWorkspace(string path)
    {
        var executable = Environment.ProcessPath ?? throw new IOException("Could not locate the application executable.");
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Directory.GetCurrentDirectory() };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        start.ArgumentList.Add("--workspace");
        start.ArgumentList.Add(path);
        Process.Start(start);
    }
}
