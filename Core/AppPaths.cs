using System.Text.Json;
using System.Text.Json.Serialization;

namespace IncoConnector;

public static class AppPaths
{
    private sealed record ProjectPaths(string DataRoot, string ProjectFolder);
    private static readonly AsyncLocal<ProjectPaths?> ActiveProject = new();

    public static readonly string WorkspaceDirectory = FindBaseDirectory();
    public static string BaseDirectory => ActiveProject.Value?.DataRoot ?? WorkspaceDirectory;
    public static string ProjectDirectory => ActiveProject.Value?.ProjectFolder ?? WorkspaceDirectory;

    public static IDisposable UseProject(string dataRoot, string projectFolder)
    {
        var previous = ActiveProject.Value;
        ActiveProject.Value = new(dataRoot, projectFolder);
        return new RestoreProject(previous);
    }

    private sealed class RestoreProject(ProjectPaths? previous) : IDisposable
    {
        public void Dispose() => ActiveProject.Value = previous;
    }
    public static string PythonEnvironmentDirectory => Path.Combine(ProjectDirectory, ".venv");
    public static string PythonExecutablePath => Path.Combine(PythonEnvironmentDirectory, OperatingSystem.IsWindows() ? "Scripts/python.exe" : "bin/python");
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    public static string Resolve(string path) => Resolve(path, BaseDirectory);

    public static string Resolve(string path, string workspace)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var expanded = Environment.ExpandEnvironmentVariables(path);
        return Path.IsPathRooted(expanded) ? expanded : Path.GetFullPath(Path.Combine(workspace, expanded));
    }

    public static string ResolveProjectFile(string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(BaseDirectory));
        var resolved = Path.GetFullPath(path.Trim(), root);
        var relative = Path.GetRelativePath(root, resolved);
        if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar).Any(part => part.StartsWith('.')))
            throw new InvalidOperationException("Choose a file inside the project folder, outside hidden paths.");
        for (var current = resolved; !string.Equals(current, root, StringComparison.OrdinalIgnoreCase); current = Path.GetDirectoryName(current)!)
            if ((File.Exists(current) || Directory.Exists(current)) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("Linked project files are not supported.");
        return resolved;
    }

    public static string UserDirectory => Environment.GetEnvironmentVariable("INCO_APP_DATA") is { Length: > 0 } directory
        ? Path.GetFullPath(directory)
        : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IncoConnector");

    private static string FindBaseDirectory()
    {
        var workspace = Environment.GetEnvironmentVariable("INCO_WORKSPACE");
        if (!string.IsNullOrWhiteSpace(workspace)) return Path.GetFullPath(workspace);
        return Path.Combine(UserDirectory, "Workspace");
    }
}
