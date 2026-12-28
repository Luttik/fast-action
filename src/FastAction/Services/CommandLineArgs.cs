using System.Text;

namespace FastAction.Services;

/// <summary>
/// Splits and joins argument strings using the standard Windows rules
/// (CommandLineToArgvW), so <c>Split(Join(args))</c> always returns the same arguments.
/// </summary>
public static class CommandLineArgs
{
    /// <exception cref="FormatException">A quote is opened but never closed.</exception>
    public static List<string> Split(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var current = new StringBuilder();
        var inArgument = false;
        var inQuotes = false;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (!inQuotes && char.IsWhiteSpace(c))
            {
                if (inArgument)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    inArgument = false;
                }

                i++;
                continue;
            }

            inArgument = true;
            if (c == '\\')
            {
                var start = i;
                while (i < text.Length && text[i] == '\\')
                {
                    i++;
                }

                var count = i - start;
                if (i >= text.Length || text[i] != '"')
                {
                    current.Append('\\', count);
                    continue;
                }

                // Backslashes are only special in front of a quote: 2n => n, 2n+1 => n + literal quote.
                current.Append('\\', count / 2);
                if (count % 2 == 1)
                {
                    current.Append('"');
                    i++;
                }

                continue;
            }

            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else
            {
                current.Append(c);
            }

            i++;
        }

        if (inQuotes)
        {
            throw new FormatException(
                "The arguments have a quote that is never closed. A folder ending in \\ needs \\\\ before the closing quote.");
        }

        if (inArgument)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    public static string Join(IEnumerable<string>? args) =>
        args is null ? string.Empty : string.Join(' ', args.Select(Quote));

    private static string Quote(string arg)
    {
        if (arg.Length > 0 && !arg.Any(char.IsWhiteSpace) && !arg.Contains('"', StringComparison.Ordinal))
        {
            return arg;
        }

        var sb = new StringBuilder(arg.Length + 2).Append('"');
        var backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            // Double the backslashes in front of a quote, and escape the quote itself.
            sb.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes);
            backslashes = 0;
            sb.Append(c);
        }

        return sb.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
