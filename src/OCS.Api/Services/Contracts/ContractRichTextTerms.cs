using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OCS.Api.Services;

public static class ContractRichTextTerms
{
    public const string Prefix = "OCS_RICH_TEXT_V1:";

    public static bool IsRich(string? terms) => terms?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    public static XElement? Parse(string? terms)
    {
        if (!IsRich(terms)) return null;
        try { return XElement.Parse("<root>" + terms![Prefix.Length..] + "</root>"); }
        catch { return null; }
    }

    public static string ToPlainText(string? terms)
    {
        if (!IsRich(terms)) return terms ?? "";
        var root = Parse(terms);
        if (root is null) return WebUtility.HtmlDecode(Regex.Replace(terms![Prefix.Length..], "<[^>]*>", " "));
        var output = new StringBuilder();
        void Append(XNode node)
        {
            if (node is XText text) { output.Append(text.Value); return; }
            if (node is not XElement element) return;
            var tag = element.Name.LocalName;
            if (tag == "br") { output.AppendLine(); return; }
            if (tag == "li") output.Append("- ");
            foreach (var child in element.Nodes()) Append(child);
            if (tag is "p" or "li") output.AppendLine();
        }
        foreach (var node in root.Nodes()) Append(node);
        return output.ToString().Trim();
    }
}
