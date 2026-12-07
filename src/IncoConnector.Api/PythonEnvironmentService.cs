using System.Diagnostics;
using IncoConnector.Application;

namespace IncoConnector.Api;

public sealed record PythonEnvironmentStatus(bool Exists, bool Ready, string PythonVersion, string Interpreter, string EnvironmentPath);
public sealed record PythonCommandResult(int ExitCode, string Output);

public sealed class PythonEnvironmentService(WorkflowRepository repository)
{
    private static string VersionFile => Path.Combine(AppPaths.ProjectDirectory, ".python-version");

    public async Task<PythonEnvironmentStatus> Status(CancellationToken token = default)
    {
        var exists = File.Exists(AppPaths.PythonExecutablePath);
        if (!exists) return new(false, false, "", AppPaths.PythonExecutablePath, AppPaths.PythonEnvironmentDirectory);
        try
        {
            var result = await Run(AppPaths.PythonExecutablePath, new[] { "--version" }, AppPaths.ProjectDirectory, TimeSpan.FromSeconds(10), token);
            return new(true, result.ExitCode == 0, result.Output.Trim(), AppPaths.PythonExecutablePath, AppPaths.PythonEnvironmentDirectory);
        }
        catch { return new(true, false, "Unable to run environment Python", AppPaths.PythonExecutablePath, AppPaths.PythonEnvironmentDirectory); }
    }

    public async Task<PythonEnvironmentStatus> Setup(string? sourceInterpreter = null, CancellationToken token = default)
    {
        RequireSavedProject();
        RequireRegularEnvironmentFolder();
        if (File.Exists(AppPaths.PythonExecutablePath))
            throw new InvalidOperationException("A project environment already exists. Use Recreate to replace it.");
        var requested = File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : "3.11";
        if (!System.Text.RegularExpressions.Regex.IsMatch(requested, @"^3\.\d{1,2}$") || !Version.TryParse(requested, out var minimum))
            throw new InvalidDataException(".python-version must contain a Python version such as 3.11.");

        var customInterpreter = !string.IsNullOrWhiteSpace(sourceInterpreter);
        var launcher = customInterpreter ? Path.GetFullPath(sourceInterpreter!) : OperatingSystem.IsWindows() ? "py" : "python3";
        if (customInterpreter && !File.Exists(launcher)) throw new InvalidOperationException($"Python executable not found: {launcher}");
        var probeArgs = !customInterpreter && OperatingSystem.IsWindows() ? new[] { "-3", "--version" } : new[] { "--version" };
        var probe = await Run(launcher, probeArgs, AppPaths.ProjectDirectory, TimeSpan.FromSeconds(10), token);
        var match = System.Text.RegularExpressions.Regex.Match(probe.Output, @"Python\s+(\d+\.\d+)(?:\.\d+)?");
        if (probe.ExitCode != 0 || !match.Success || !Version.TryParse(match.Groups[1].Value, out var installed) || installed.Major != 3 || installed < minimum)
            throw new InvalidOperationException($"Python {requested} or newer is required by .python-version, but '{launcher}' reported '{probe.Output.Trim()}'. Install a compatible Python version and retry.");
        var args = !customInterpreter && OperatingSystem.IsWindows() ? new[] { "-3", "-m", "venv", AppPaths.PythonEnvironmentDirectory }
            : new[] { "-m", "venv", AppPaths.PythonEnvironmentDirectory };
        var creation = await Run(launcher, args, AppPaths.ProjectDirectory, TimeSpan.FromMinutes(2), token);
        if (creation.ExitCode != 0)
            throw new InvalidOperationException($"Could not create the project environment using Python {installed}. Ensure the Python launcher is available.\n{creation.Output}");
        var status = await Status(token);
        if (!status.Ready || !status.PythonVersion.Contains($"Python {installed}.", StringComparison.Ordinal) && status.PythonVersion.Trim() != $"Python {installed}")
            throw new InvalidOperationException($"The created environment does not match the selected Python {installed}: {status.PythonVersion}");
        return status;
    }

    public async Task<PythonEnvironmentStatus> Recreate(string? sourceInterpreter = null, CancellationToken token = default)
    {
        RequireSavedProject();
        var directory = AppPaths.PythonEnvironmentDirectory;
        RequireRegularEnvironmentFolder();
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
        return await Setup(sourceInterpreter, token);
    }

    private static void RequireRegularEnvironmentFolder()
    {
        var path = AppPaths.PythonEnvironmentDirectory;
        if ((Directory.Exists(path) || File.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("The Python environment folder is a link. Choose a regular project folder.");
    }

    private void RequireSavedProject()
    {
        if (repository.ProjectPath is null || repository.IsJsonWorkflow)
            throw new InvalidOperationException("Save this workflow as an .inco project before creating the Python environment.");
    }
    public async Task<PythonCommandResult> Sync(CancellationToken token = default)
    {
        RequireEnvironment();
        var requirements = repository.GetRequirements();
        if (string.IsNullOrWhiteSpace(requirements)) return new(0, "There are no packages in this project's requirements.");
        var temporary = Path.Combine(AppPaths.ProjectDirectory, $".inco-requirements-{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(temporary, requirements, token);
            return await Run(AppPaths.PythonExecutablePath, new[] { "-m", "pip", "install", "-r", temporary },
                AppPaths.ProjectDirectory, TimeSpan.FromMinutes(10), token);
        }
        finally { File.Delete(temporary); }
    }

    public async Task<PythonCommandResult> Install(string package, CancellationToken token = default)
    {
        RequireEnvironment();
        if (string.IsNullOrWhiteSpace(package) || package.Length > 200 || package.Any(char.IsControl))
            throw new InvalidDataException("Enter a valid package name, optionally with a version (for example pandas==2.2.3).");
        var result = await Run(AppPaths.PythonExecutablePath, new[] { "-m", "pip", "install", package.Trim() }, AppPaths.ProjectDirectory, TimeSpan.FromMinutes(10), token);
        if (result.ExitCode != 0) return result;
        var frozen = await Run(AppPaths.PythonExecutablePath, new[] { "-m", "pip", "freeze" }, AppPaths.ProjectDirectory, TimeSpan.FromMinutes(2), token);
        if (frozen.ExitCode != 0) return frozen;
        repository.SaveRequirements(frozen.Output);
        return result;
    }

    public async Task<PythonCommandResult> Terminal(string command, CancellationToken token = default)
    {
        RequireEnvironment();
        if (string.IsNullOrWhiteSpace(command) || command.Length > 4000 || command.Any(ch => ch == '\0'))
            throw new InvalidDataException("Enter a command (up to 4,000 characters).");
        var shell = OperatingSystem.IsWindows() ? "powershell.exe" : "/bin/bash";
        var args = OperatingSystem.IsWindows() ? new[] { "-NoLogo", "-NoProfile", "-Command", command } : new[] { "-lc", command };
        var result = await Run(shell, args, AppPaths.ProjectDirectory, TimeSpan.FromMinutes(10), token, includeEnvironment: true);
        return result with { Output = result.Output.Length > 50_000 ? result.Output[^50_000..] : result.Output };
    }

    private static void RequireEnvironment()
    {
        if (!File.Exists(AppPaths.PythonExecutablePath)) throw new InvalidOperationException("Create the project Python environment first.");
    }

    private static async Task<PythonCommandResult> Run(string executable, IEnumerable<string> args, string workingDirectory,
        TimeSpan timeout, CancellationToken token, bool includeEnvironment = false)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true
        } };
        foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
        if (includeEnvironment)
        {
            process.StartInfo.Environment["VIRTUAL_ENV"] = AppPaths.PythonEnvironmentDirectory;
            var bin = Path.GetDirectoryName(AppPaths.PythonExecutablePath)!;
            process.StartInfo.Environment["PATH"] = bin + Path.PathSeparator + process.StartInfo.Environment["PATH"];
            process.StartInfo.Environment["PYTHONNOUSERSITE"] = "1";
            foreach (var (name, value) in SystemVariables.Read()) process.StartInfo.Environment[name] = value;
        }
        try { process.Start(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        { throw new InvalidOperationException($"Could not start '{executable}': {ex.Message}", ex); }
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutSource.CancelAfter(timeout);
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeoutSource.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeoutSource.Token);
            await process.WaitForExitAsync(timeoutSource.Token);
            var output = await stdout + await stderr;
            return new(process.ExitCode, output);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            if (!token.IsCancellationRequested) throw new TimeoutException($"Command exceeded {timeout.TotalMinutes:0} minute(s).");
            throw;
        }
    }
}
