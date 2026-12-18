using System.Text;

namespace LaundryTrack.Services;

/// <summary>
/// Lightweight, dependency-free PDF 1.4 generator that converts plain-text reports
/// into formatted, paginated binary PDF documents.
/// </summary>
public static class SimplePdfGenerator
{
    /// <summary>
    /// Generates raw PDF bytes from report header and body lines.
    /// </summary>
    /// <param name="title">Main title of the report displayed at the top of page 1.</param>
    /// <param name="lines">Collection of plain text lines to be rendered in the document.</param>
    /// <returns>Byte array representing a valid PDF-1.4 file.</returns>
    public static byte[] Generate(string title, IReadOnlyList<string> lines)
    {
        // Break long lines to fit standard letter width (max 96 chars)
        var wrappedLines = lines.SelectMany(WrapLine).ToList();

        // Paginate lines into 48 lines per page
        var pages = wrappedLines.Chunk(48).Select(page => page.ToArray()).ToArray();
        if (pages.Length == 0) pages = [Array.Empty<string>()];

        // Object numbering:
        // 1: Catalog
        // 2: Pages tree
        // 3..2+N*2: Page definitions and Content streams
        // Final: Standard Type1 Helvetica Font dictionary
        var fontObjectId = 3 + pages.Length * 2;
        var objects = new string[fontObjectId + 1];

        // 1. PDF Root Catalog
        objects[1] = "<< /Type /Catalog /Pages 2 0 R >>";

        // 2. Pages Parent Collection
        var pageRefs = string.Join(" ", Enumerable.Range(0, pages.Length).Select(i => $"{3 + i * 2} 0 R"));
        objects[2] = $"<< /Type /Pages /Kids [{pageRefs}] /Count {pages.Length} >>";

        // 3. Page and Content Stream Objects
        for (var i = 0; i < pages.Length; i++)
        {
            var pageId = 3 + i * 2;
            var contentId = pageId + 1;
            objects[pageId] = $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 {fontObjectId} 0 R >> >> /Contents {contentId} 0 R >>";
            objects[contentId] = StreamObject(CreatePageContent(title, pages[i], i));
        }

        // 4. Built-in Helvetica Font
        objects[fontObjectId] = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>";

        // 5. Build PDF byte stream with cross-reference (xref) table
        using var output = new MemoryStream();
        Write(output, "%PDF-1.4\n");

        var offsets = new long[objects.Length];
        for (var i = 1; i < objects.Length; i++)
        {
            offsets[i] = output.Position;
            Write(output, $"{i} 0 obj\n{objects[i]}\nendobj\n");
        }

        // Write xref table and file trailer
        var xrefOffset = output.Position;
        Write(output, $"xref\n0 {objects.Length}\n0000000000 65535 f \n");
        for (var i = 1; i < offsets.Length; i++)
        {
            Write(output, $"{offsets[i]:D10} 00000 n \n");
        }

        Write(output, $"trailer\n<< /Size {objects.Length} /Root 1 0 R /Info << /Title ({Escape(title)}) /Producer (LaundryTrack) >> >>\nstartxref\n{xrefOffset}\n%%EOF");
        return output.ToArray();
    }

    /// <summary>
    /// Builds raw PostScript text drawing operations for a single PDF page.
    /// </summary>
    private static string CreatePageContent(string title, IReadOnlyList<string> lines, int pageIndex)
    {
        var content = new StringBuilder();

        // Draw header title
        content.Append("BT /F1 17 Tf 48 752 Td (").Append(Escape(title)).Append(") Tj ET\n");
        if (pageIndex > 0)
        {
            content.Append("BT /F1 9 Tf 48 735 Td (Continued) Tj ET\n");
        }

        // Draw content lines
        var y = pageIndex == 0 ? 724 : 716;
        foreach (var line in lines)
        {
            var size = line.Length > 0 && line == line.ToUpperInvariant() ? 10 : 9;
            content.Append("BT /F1 ").Append(size).Append(" Tf 48 ").Append(y).Append(" Td (").Append(Escape(line)).Append(") Tj ET\n");
            y -= 14;
        }

        return content.ToString();
    }

    /// <summary>
    /// Wraps content text within a PDF stream object.
    /// </summary>
    private static string StreamObject(string content)
    {
        var bytes = Encoding.ASCII.GetByteCount(content);
        return $"<< /Length {bytes} >>\nstream\n{content}endstream";
    }

    /// <summary>
    /// Normalizes Unicode typography characters to ASCII and breaks lines exceeding width.
    /// </summary>
    private static IEnumerable<string> WrapLine(string line)
    {
        const int max = 96;
        var normalized = line.Replace("₱", "PHP ").Replace('–', '-').Replace('—', '-').Replace('·', '|');
        if (string.IsNullOrWhiteSpace(normalized))
        {
            yield return "";
            yield break;
        }

        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var current = new StringBuilder();
        foreach (var word in words)
        {
            if (current.Length > 0 && current.Length + word.Length + 1 > max)
            {
                yield return ToAscii(current.ToString());
                current.Clear();
            }
            if (current.Length > 0) current.Append(' ');
            current.Append(word);
        }
        if (current.Length > 0) yield return ToAscii(current.ToString());
    }

    private static string ToAscii(string value) => new(value.Select(c => c <= 127 ? c : '?').ToArray());
    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    private static void Write(Stream stream, string value)
    {
        var bytes = Encoding.ASCII.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
    }
}
