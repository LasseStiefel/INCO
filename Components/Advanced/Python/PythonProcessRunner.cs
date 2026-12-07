using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IncoConnector;

internal static class PythonProcessRunner
{
    public static async Task<JsonObject> RunAsync(string executable, string runner, JsonObject request,
        int timeoutSeconds, CancellationToken token, Action<string>? log = null) =>
        JsonStore.ValidateTable(await RunPayloadAsync(executable, runner, request, timeoutSeconds, token, log));

    public static async Task<JsonNode?> RunPayloadAsync(string executable, string runner, JsonObject request,
        int timeoutSeconds, CancellationToken token, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(executable)) throw new InvalidOperationException("Python executable is not configured.");
        if (timeoutSeconds < 1) throw new InvalidOperationException("Python timeout must be at least one second.");
        using var process = new Process { StartInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = AppPaths.BaseDirectory
        } };
        process.StartInfo.ArgumentList.Add("-c");
        process.StartInfo.ArgumentList.Add(runner);
        foreach (var (name, value) in SystemVariables.Read()) process.StartInfo.Environment[name] = value;
        try { process.Start(); }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        { throw new InvalidOperationException($"Could not start Python '{executable}': {ex.Message}", ex); }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.WriteAsync(request.ToJsonString().AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            var output = await outputTask;
            var error = await errorTask;
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Python process failed (exit code {process.ExitCode}): {Trim(error)}");
            if (!string.IsNullOrWhiteSpace(error)) log?.Invoke(Trim(error));
            JsonNode? parsed;
            try { parsed = JsonNode.Parse(output); }
            catch (JsonException ex) { throw new InvalidOperationException($"Python output is not valid JSON: {ex.Message}", ex); }
            return parsed;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException($"Python process exceeded the {timeoutSeconds}-second timeout."); }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    private static string Trim(string value) => value.Length <= 4000 ? value.Trim() : value[^4000..].Trim();
}
