using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SimBridge;

internal static class CreatePdfChecks
{
    public static async Task Run()
    {
        var folder = Path.Combine(Path.GetTempPath(), "simbridge-pdf-check-" + Guid.NewGuid().ToString("N"));
        var destination = Path.Combine(folder, "report.pdf");
        var settings = new CreatePdfSettings { Title = "Integration report" };
        var connector = new CreatePdfComponent(new ConnectorInstance
        {
            Id = "pdf", Name = "PDF report", ConnectorType = "create_pdf", Settings = settings
        });
        var inputPayload = new JsonObject
        {
            ["table"] = new JsonArray(Enumerable.Range(1, 40).Select(index => (JsonNode?)new JsonObject
            {
                ["Order"] = $"A-{index}",
                ["Quantity"] = index
            }).ToArray())
        };
        var input = WorkflowData.From("source", inputPayload);
        try
        {
            var result = await connector.ExecuteAsync(
                new FlowStep { Action = "create_pdf", OutputPath = destination }, "pdf", input, CancellationToken.None);
            var pdf = File.ReadAllBytes(destination);
            var pdfText = Encoding.Latin1.GetString(pdf);
            Check(Encoding.ASCII.GetString(pdf, 0, 5) == "%PDF-" &&
                Regex.Matches(pdfText, @"/Type\s*/Page\b").Count > 1,
                "Create PDF writes a valid multi-page PDF to an absolute path outside the project folder");
            Check(JsonNode.DeepEquals(result.Data.RequireSingle(), inputPayload) && result.Message.Contains(destination),
                "Create PDF passes input records onward and reports the chosen destination");
            Check(CreatePdfComponent.ResolvePdfPath("workflow_report.pdf") ==
                Path.GetFullPath(Path.Combine(AppPaths.BaseDirectory, "workflow_report.pdf")),
                "Relative PDF paths continue to resolve inside the project folder");
            try
            {
                CreatePdfComponent.ResolvePdfPath("..\\outside.pdf");
                throw new Exception("PDF path escaped the project folder");
            }
            catch (InvalidOperationException) { Console.WriteLine("PASS: Relative PDF paths cannot escape the project folder"); }
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }
}
