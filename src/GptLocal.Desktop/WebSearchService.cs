using System.Net;
using System.Text.RegularExpressions;

namespace GptLocal.Desktop;

internal static class WebSearchService
{
    public static async Task<string> SearchAsync(HttpClient http, string query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query)) return "搜索词为空。";
        var url = "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query.Trim());
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/126 Safari/537.36");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var html = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"网页搜索失败（HTTP {(int)response.StatusCode}）。");

        var links = Regex.Matches(html, "(?is)<a[^>]*class=[\"'][^'\"']*result__a[^'\"']*[\"'][^>]*href=[\"']([^\"']+)[\"'][^>]*>(.*?)</a>");
        var results = new List<string>();
        foreach (Match match in links)
        {
            var href = WebUtility.HtmlDecode(match.Groups[1].Value);
            var title = Clean(match.Groups[2].Value);
            if (href.Contains("duckduckgo.com/y.js", StringComparison.OrdinalIgnoreCase)) continue;
            var snippet = "";
            var after = html.Substring(match.Index + match.Length, Math.Min(1800, html.Length - match.Index - match.Length));
            var snippetMatch = Regex.Match(after, "(?is)(?:class=[\"'][^\"']*result__snippet[^\"']*[\"'][^>]*>)(.*?)(?:</(?:a|div)>|$)");
            if (snippetMatch.Success) snippet = Clean(snippetMatch.Groups[1].Value);
            if (title.Length == 0 || href.Length == 0) continue;
            results.Add($"{results.Count + 1}. {title}\n{snippet}\n链接：{href}");
            if (results.Count >= 8) break;
        }
        return results.Count == 0
            ? "没有解析到搜索结果。搜索网站可能改变了页面结构或暂时限制请求。请尝试更换关键词，或稍后重试。"
            : $"联网搜索：{query}\n\n" + string.Join("\n\n", results);
    }

    private static string Clean(string html)
    {
        var text = Regex.Replace(html, "(?is)<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        return Regex.Replace(text, "\\s+", " ").Trim();
    }
}
