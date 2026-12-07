using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PdfSharpCore;
using PdfSharpCore.Drawing;
using PdfSharpCore.Fonts;
using PdfSharpCore.Pdf;
using PdfSharpCore.Utils;

namespace IncoConnector;

public sealed class CreatePdfSettings : ConnectorSettings
{
    [JsonPropertyName("title")] public string Title { get; set; } = "Workflow report";
}

public sealed class CreatePdfComponent(ConnectorInstance config) : ConnectorBase<CreatePdfSettings>(config)
{
    static CreatePdfComponent()
    {
        GlobalFontSettings.FontResolver = new FontResolver();
    }

    public override string TypeName => "create_pdf";
    public override JsonObject FetchJson() => throw new InvalidOperationException("Create PDF requires incoming workflow records.");

    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "create_pdf") return await base.ExecuteAsync(step, nodeId, input, token);
        var payload = JsonStore.ValidateTable(input.RequireSingle());
        var destination = ResolvePdfPath(step.OutputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            token.ThrowIfCancellationRequested();
            await Task.Run(() => CreatePdf(payload, temporary, Settings.Title), CancellationToken.None);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        var count = payload["table"]!.AsArray().Count;
        return new(input.Copy(), $"Created PDF with {count} row(s): {step.OutputPath}");
    }

    public static string ResolvePdfPath(string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath)) throw new InvalidOperationException("Choose a PDF output path.");
        var path = configuredPath.Replace('/', Path.DirectorySeparatorChar).Trim();
        if (Path.IsPathRooted(path))
        {
            var absolute = Path.GetFullPath(path);
            if (!Path.GetExtension(absolute).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("PDF output path must have a .pdf extension.");
            return absolute;
        }
        var resolved = AppPaths.ResolveProjectFile(path);
        if (!Path.GetExtension(resolved).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("PDF output path must have a .pdf extension.");
        return resolved;
    }

    private static void CreatePdf(JsonObject payload, string path, string title)
    {
        var records = payload["table"]!.AsArray().Select(row => row!.AsObject()).ToList();
        var columns = records.FirstOrDefault()?.Select(cell => cell.Key).ToList() ?? [];
        var reportTitle = string.IsNullOrWhiteSpace(title) ? "Workflow report" : title.Trim();
        using var document = new PdfDocument();
        document.Info.Title = reportTitle;

        const double margin = 36;
        const double headerHeight = 28;
        const double rowHeight = 26;
        const double footerHeight = 28;
        var titleFont = new XFont("Arial", 20, XFontStyle.Bold);
        var summaryFont = new XFont("Arial", 9);
        var headerFont = new XFont("Arial", Math.Clamp(8 - columns.Count / 15d, 5, 8), XFontStyle.Bold);
        var rowFont = new XFont("Arial", Math.Clamp(7 - columns.Count / 20d, 5, 7));
        var border = new XPen(XColor.FromArgb(190, 195, 205), .5);
        var headerFill = new XSolidBrush(XColor.FromArgb(48, 55, 96));
        var alternateFill = new XSolidBrush(XColor.FromArgb(240, 245, 252));
        var pageNumber = 0;
        PdfPage page = null!;
        XGraphics graphics = null!;
        double pageWidth = 0;
        double pageHeight = 0;
        double columnWidth = 0;
        double y = 0;

        void StartPage()
        {
            graphics?.Dispose();
            page = document.AddPage();
            page.Size = PageSize.A4;
            page.Orientation = PageOrientation.Landscape;
            graphics = XGraphics.FromPdfPage(page);
            pageWidth = page.Width.Point;
            pageHeight = page.Height.Point;
            columnWidth = columns.Count == 0 ? 0 : (pageWidth - margin * 2) / columns.Count;
            y = margin;
            pageNumber++;
            graphics.DrawString(reportTitle, titleFont, XBrushes.Black, new XRect(margin, y, pageWidth - margin * 2, 28), XStringFormats.TopLeft);
            y += 30;
            graphics.DrawString($"{records.Count} record(s)", summaryFont, XBrushes.Gray, new XRect(margin, y, pageWidth - margin * 2, 16), XStringFormats.TopLeft);
            y += 22;
            if (columns.Count > 0)
            {
                for (var index = 0; index < columns.Count; index++)
                    DrawCell(columns[index], index, y, headerHeight, headerFont, XBrushes.White, headerFill);
                y += headerHeight;
            }
        }

        void DrawCell(string text, int columnIndex, double top, double height, XFont font, XBrush textBrush, XBrush? fill = null)
        {
            var rectangle = new XRect(margin + columnIndex * columnWidth, top, columnWidth, height);
            if (fill is not null) graphics.DrawRectangle(fill, rectangle);
            graphics.DrawRectangle(border, rectangle);
            var fitted = FitText(graphics, text, font, columnWidth - 8);
            graphics.DrawString(fitted, font, textBrush,
                new XRect(rectangle.X + 4, rectangle.Y + 3, rectangle.Width - 8, rectangle.Height - 6), XStringFormats.CenterLeft);
        }

        try
        {
            StartPage();
            if (columns.Count == 0)
                graphics.DrawString("No records to display.", rowFont, XBrushes.Black, new XRect(margin, y, pageWidth - margin * 2, rowHeight), XStringFormats.TopLeft);
            else
            {
                for (var rowIndex = 0; rowIndex < records.Count; rowIndex++)
                {
                    if (y + rowHeight > pageHeight - margin - footerHeight)
                    {
                        DrawFooter();
                        StartPage();
                    }
                    var record = records[rowIndex];
                    for (var columnIndex = 0; columnIndex < columns.Count; columnIndex++)
                    {
                        var value = record.TryGetPropertyValue(columns[columnIndex], out var cell) ? JsonStore.JsonValueToText(cell) : "";
                        DrawCell(value, columnIndex, y, rowHeight, rowFont, XBrushes.Black, rowIndex % 2 == 1 ? alternateFill : XBrushes.White);
                    }
                    y += rowHeight;
                }
            }
            DrawFooter();
            document.Save(path);
        }
        finally { graphics?.Dispose(); }

        void DrawFooter()
        {
            graphics.DrawString($"Page {pageNumber}", summaryFont, XBrushes.Gray,
                new XRect(margin, pageHeight - margin - footerHeight, pageWidth - margin * 2, footerHeight), XStringFormats.Center);
        }
    }

    private static string FitText(XGraphics graphics, string value, XFont font, double maximumWidth)
    {
        var text = value.Replace('\r', ' ').Replace('\n', ' ');
        if (graphics.MeasureString(text, font).Width <= maximumWidth) return text;
        const string ellipsis = "...";
        var low = 0;
        var high = text.Length;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (graphics.MeasureString(text[..middle] + ellipsis, font).Width <= maximumWidth) low = middle;
            else high = middle - 1;
        }
        return text[..low] + ellipsis;
    }
}

public sealed class CreatePdfDefinition : ConnectorDefinition<CreatePdfSettings>
{
    public override string Type => "create_pdf";
    public override string DisplayName => "Create PDF";
    public override ComponentCategory Category => ComponentCategory.Tool;
    public override string HelpText => "Create a titled PDF table from incoming records and pass the records onward.";
    public override string DefaultOutputPath => "workflow_report.pdf";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("title", "PDF title", FieldKind.Text, DefaultValue: "Workflow report", Placeholder: "Monthly orders")
    };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[]
    {
        new FlowAction("create_pdf", "Create PDF", DataBehavior: FlowDataBehavior.Save)
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new CreatePdfComponent(instance);
}
