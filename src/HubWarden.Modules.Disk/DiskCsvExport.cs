using System.Globalization;
using System.Text;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Disk;

/// <summary>
/// D-07: writes a scan result as CSV (one line per file or folder, largest first, depth-first).
/// Only written to a file the user picks; nothing leaves the PC.
/// </summary>
public static class DiskCsvExport
{
    /// <summary>
    /// Writes the tree under <paramref name="root"/>. <paramref name="separator"/> should be the list separator
    /// of the user's culture (";" in French Excel, "," in English) so the file opens in columns.
    /// Returns the number of data lines.
    /// </summary>
    public static async Task<long> WriteAsync(DiskNode root, TextWriter writer, string separator, CultureInfo culture, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentException.ThrowIfNullOrEmpty(separator);
        ArgumentNullException.ThrowIfNull(culture);

        await writer.WriteLineAsync(Line(separator, T("Path"), T("Type"), T("Size (bytes)"), T("Size"), T("% of parent"), T("Files"), T("Modified"))).ConfigureAwait(false);

        long count = 0;
        var stack = new Stack<DiskNode>();
        stack.Push(root);
        while (stack.TryPop(out var node))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var type = node.IsVirtual ? T("Unreadable") : node.IsDirectory ? T("Folder") : T("File");
            var modified = node.IsVirtual || node.LastWriteUtc == default
                ? string.Empty
                : node.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            await writer.WriteLineAsync(Line(
                separator,
                node.FullPath,
                type,
                node.Size.ToString(CultureInfo.InvariantCulture),
                ByteSize.Format(node.Size),
                (node.ShareOfParent * 100).ToString("0.0", culture),
                node.FileCount.ToString(CultureInfo.InvariantCulture),
                modified)).ConfigureAwait(false);
            count++;

            // Push in reverse so the largest child comes out first.
            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(node.Children[i]);
            }
        }

        return count;
    }

    /// <summary>
    /// One CSV field. Neutralises spreadsheet formulas (a file named "=cmd|..." must not run in Excel:
    /// "CSV injection") by prefixing a quote, and quotes fields that hold the separator, quotes or line breaks.
    /// </summary>
    public static string Field(string value, string separator)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n')
        {
            value = "'" + value;
        }

        var needsQuotes = value.Contains(separator, StringComparison.Ordinal)
            || value.Contains('"', StringComparison.Ordinal)
            || value.Contains('\n', StringComparison.Ordinal)
            || value.Contains('\r', StringComparison.Ordinal)
            || value.StartsWith('\'');
        return needsQuotes ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static string Line(string separator, params string[] fields)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < fields.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(separator);
            }

            sb.Append(Field(fields[i], separator));
        }

        return sb.ToString();
    }
}
