using Microsoft.JSInterop;

namespace LaundryTrack.Services;

/// <summary>
/// Infrastructure service for report output: PDF generation and browser-side printing.
/// </summary>
public sealed class ReportService(IJSRuntime js)
{
    private const string ReportTitle = "LaundryTrack Shop Report";

    /// <summary>
    /// Generates a fixed-layout PDF from the supplied report lines and downloads it in the browser.
    /// </summary>
    /// <param name="lines">Plain-text lines that make up the report body.</param>
    /// <returns>A success result, or a failure result when generation fails.</returns>
    public async Task<OperationResult> ExportPdfAsync(IReadOnlyList<string> lines)
    {
        try
        {
            var pdf = SimplePdfGenerator.Generate(ReportTitle, lines);
            var fileName = $"LaundryTrack-Report-{DateTime.Now:yyyyMMdd-HHmmss}.pdf";

            await js.InvokeVoidAsync("laundryTrack.downloadBase64", fileName, Convert.ToBase64String(pdf));

            return OperationResult.Ok("Your fixed-layout PDF report has been generated.");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Could not generate the PDF report: {ex.Message}");
        }
    }

    /// <summary>
    /// Opens the browser's native print dialog for the receipt view.
    /// </summary>
    public async Task PrintAsync()
    {
        await js.InvokeVoidAsync("laundryTrack.print");
    }
}
