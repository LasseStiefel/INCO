using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimBridge;

internal static class ConnectorConversionScript
{
    private const string Python = """
        import contextlib
        import json
        import sys

        request = json.load(sys.stdin)
        scope = {}
        with contextlib.redirect_stdout(sys.stderr):
            exec(compile(request["script"], "<connector conversion>", "exec"), scope)
            convert = scope.get("convert")
            if not callable(convert):
                raise ValueError("Define a convert function.")
            if request["cells"]:
                output = []
                for value in request["input"]:
                    try:
                        converted = convert(value)
                        json.dumps(converted, allow_nan=False)
                        output.append({"ok": True, "value": converted})
                    except Exception as error:
                        output.append({"ok": False, "error": str(error)[:300]})
            else:
                output = convert(request["input"])
        print(json.dumps(output, allow_nan=False))
        """;

    public static Task<JsonNode?> RunAsync(string language, string script, JsonArray input, bool cells, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(script)) throw new InvalidOperationException("Enter a conversion script.");
        if (script.Length > 30000) throw new InvalidOperationException("Conversion scripts are limited to 30,000 characters.");
        return language switch
        {
            "python" => RunPythonAsync(script, input, cells, token),
            "csharp" => RunCSharpAsync(script, input, cells, token),
            _ => throw new InvalidOperationException("Choose Python or C# for the conversion.")
        };
    }

    private static Task<JsonNode?> RunPythonAsync(string script, JsonArray input, bool cells, CancellationToken token)
    {
        if (!File.Exists(AppPaths.PythonExecutablePath))
            throw new InvalidOperationException("Create the Python environment in Settings before running Python conversions.");
        return PythonProcessRunner.RunPayloadAsync(AppPaths.PythonExecutablePath, Python, new JsonObject
        {
            ["script"] = script, ["input"] = input.DeepClone(), ["cells"] = cells
        }, 30, token);
    }

    private static async Task<JsonNode?> RunCSharpAsync(string script, JsonArray input, bool cells, CancellationToken token)
    {
        var target = $"net{Environment.Version.Major}.0";
        var directory = Directory.CreateTempSubdirectory("simbridge-convert-");
        try
        {
            var project = Path.Combine(directory.FullName, "Conversion.csproj");
            await File.WriteAllTextAsync(project, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>{target}</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                </Project>
                """, token);
            var declaration = cells ? "static JsonNode? Apply(JsonNode? value)" : "static JsonNode? Apply(JsonArray data)";
            var invocation = cells ? """
                var result = new JsonArray();
                foreach (var value in input)
                {
                    try
                    {
                        var converted = Apply(value);
                        _ = converted?.ToJsonString();
                        result.Add(new JsonObject { ["ok"] = true, ["value"] = converted?.DeepClone() });
                    }
                    catch (Exception error)
                    {
                        result.Add(new JsonObject { ["ok"] = false, ["error"] = error.Message });
                    }
                }
                """ : "var result = Apply(input);";
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "Program.cs"), $$"""
                using System.Globalization;
                using System.Text.Json;
                using System.Text.Json.Nodes;

                var output = Console.Out;
                Console.SetOut(Console.Error);
                var input = JsonNode.Parse(Console.In.ReadToEnd())!.AsArray();
                {{invocation}}
                output.WriteLine(result?.ToJsonString() ?? "null");

                {{declaration}}
                {
                #line 1 "Connector conversion"
                {{script}}
                #line default
                }
                """, token);
            var build = await RunDotnetAsync(directory.FullName, ["build", project, "--nologo", "--verbosity", "quiet"], "", 60, token);
            if (build.Code != 0) throw new InvalidOperationException("C# conversion could not compile. " + Limit(build.Output + build.Error));
            var binary = Path.Combine(directory.FullName, "bin", "Debug", target, "Conversion.dll");
            var result = await RunDotnetAsync(AppPaths.BaseDirectory, [binary], input.ToJsonString(), 30, token);
            if (result.Code != 0) throw new InvalidOperationException("C# conversion failed. " + Limit(result.Error));
            return JsonNode.Parse(result.Output);
        }
        finally
        {
            try { directory.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<(int Code, string Output, string Error)> RunDotnetAsync(string directory,
        string[] arguments, string input, int seconds, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            }
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        process.StartInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        try { process.Start(); }
        catch (Win32Exception ex) { throw new InvalidOperationException("The .NET SDK is required for C# conversions.", ex); }
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            if (input.Length > 0) await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException($"C# conversion exceeded {seconds} seconds."); }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
            }
        }
    }

    private static string Limit(string output) => output.Length > 3000 ? output[..3000].Trim() : output.Trim();
}
