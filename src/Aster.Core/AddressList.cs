using System.Text;

namespace Aster.Core;

/// <summary>Parses what people type in To/Cc boxes: addresses separated by commas or semicolons,
/// optionally with names, e.g. <c>"Doe, John" &lt;john@x.com&gt;; ann@y.com</c>.</summary>
public static class AddressList
{
    public static bool TryParse(string? text, out List<MailAddress> addresses, out string? invalid)
    {
        addresses = [];
        invalid = null;
        foreach (var token in Split(text ?? ""))
        {
            if (!System.Net.Mail.MailAddress.TryCreate(token, out var parsed))
            {
                invalid = token;
                return false;
            }
            addresses.Add(new MailAddress(parsed.DisplayName, parsed.Address));
        }
        return true;
    }

    /// <summary>Formats addresses so <see cref="TryParse"/> reads them back unchanged.</summary>
    public static string Format(IEnumerable<MailAddress> addresses) =>
        string.Join("; ", addresses.Select(FormatOne));

    private static string FormatOne(MailAddress a)
    {
        if (string.IsNullOrWhiteSpace(a.Name) || a.Name == a.Address) return a.Address;
        var name = a.Name.IndexOfAny([',', ';', '"', '<', '>']) >= 0 ? "\"" + a.Name.Replace("\"", "") + "\"" : a.Name;
        return $"{name} <{a.Address}>";
    }

    /// <summary>Splits on , and ; except inside quotes or angle brackets.</summary>
    private static IEnumerable<string> Split(string text)
    {
        var current = new StringBuilder();
        bool inQuotes = false, inAngle = false;
        foreach (var c in text)
        {
            switch (c)
            {
                case '"': inQuotes = !inQuotes; break;
                case '<' when !inQuotes: inAngle = true; break;
                case '>' when !inQuotes: inAngle = false; break;
                case ',' or ';' when !inQuotes && !inAngle:
                    if (current.ToString().Trim() is { Length: > 0 } done) yield return done;
                    current.Clear();
                    continue;
            }
            current.Append(c);
        }
        if (current.ToString().Trim() is { Length: > 0 } last) yield return last;
    }
}
