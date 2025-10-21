using Markdig;
using Ganss.Xss;
using System.Text.RegularExpressions;

public sealed class MarkdownService
{
    private readonly MarkdownPipeline _pipeline;
    private readonly HtmlSanitizer _sanitizer;

    public MarkdownService()
    {
        _pipeline = new MarkdownPipelineBuilder()
          .UseAdvancedExtensions()
          .UseFigures()  // Enables figure/figcaption support
          .Build();

        _sanitizer = new HtmlSanitizer();
        // Allow additional attributes for SEO
        _sanitizer.AllowedAttributes.Add("loading");
        _sanitizer.AllowedAttributes.Add("decoding");
        _sanitizer.AllowedAttributes.Add("fetchpriority");
        _sanitizer.AllowedAttributes.Add("srcset");
        _sanitizer.AllowedAttributes.Add("class");
        _sanitizer.AllowedAttributes.Add("Class");
        _sanitizer.AllowedAttributes.Add("sizes");
        _sanitizer.AllowedAttributes.Add("width");
        _sanitizer.AllowedAttributes.Add("ObjectPosition");
        _sanitizer.AllowedAttributes.Add("height");
        _sanitizer.AllowedAttributes.Add("type");
        _sanitizer.AllowedAttributes.Add("Fixed");
        _sanitizer.AllowedAttributes.Add("Heigth");
        _sanitizer.AllowedAttributes.Add("Fluid");
        _sanitizer.AllowedAttributes.Add("Elevation");
        // Allow picture/source elements for responsive images
        _sanitizer.AllowedTags.Add("picture");
        _sanitizer.AllowedTags.Add("source");
        _sanitizer.AllowedTags.Add("figure");
        _sanitizer.AllowedTags.Add("figcaption");
        _sanitizer.AllowedTags.Add("Mudcontainer");
    }

    public string ToHtml(string? markdown, bool sanitize = true)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";

        var html = Markdown.ToHtml(markdown, _pipeline);

        // Transform Directus images to <picture> and enhance others
        html = TransformImages(html);

        return sanitize ? _sanitizer.Sanitize(html) : html;
    }



    private static string TransformImages(string html)
    {
        // Generic <img> pattern
        var imgPattern = @"<img([^>]*?)src=""([^""]*?)""([^>]*?)>";

        return Regex.Replace(html, imgPattern, match =>
        {
            var beforeSrc = match.Groups[1].Value;
            var srcValue = match.Groups[2].Value;
            var afterSrc = match.Groups[3].Value;

            // Remove inline styles to avoid CSP issues
            beforeSrc = Regex.Replace(beforeSrc, @"\s*style\s*=\s*""[^""]*""", string.Empty, RegexOptions.IgnoreCase);
            afterSrc = Regex.Replace(afterSrc, @"\s*style\s*=\s*""[^""]*""", string.Empty, RegexOptions.IgnoreCase);

            // Extract alt text
            var altMatch = Regex.Match(beforeSrc + afterSrc, @"alt\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase);
            var altText = altMatch.Success ? altMatch.Groups[1].Value : "Article image";

            // If this is a Directus asset, output a <picture> with presets
            var directusMatch = Regex.Match(srcValue, @"^https://cms\.exileplanet\.com/assets/([^\?""']+)", RegexOptions.IgnoreCase);
            if (directusMatch.Success)
            {
                var assetId = directusMatch.Groups[1].Value;
                // Build URLs using Directus presets: avifupscaler (default) and upscaler (fallback)
                var avifUrl = $"https://cms.exileplanet.com/assets/{assetId}?key=avifupscaler";
                var fallbackUrl = $"https://cms.exileplanet.com/assets/{assetId}?key=upscaler";

                // Prefer any width/height present originally
                var widthMatch = Regex.Match(beforeSrc + afterSrc, @"\bwidth\s*=\s*""?(\d+)""?", RegexOptions.IgnoreCase);
                var heightMatch = Regex.Match(beforeSrc + afterSrc, @"\bheight\s*=\s*""?(\d+)""?", RegexOptions.IgnoreCase);
                var widthAttr = widthMatch.Success ? $" width=\"{widthMatch.Groups[1].Value}\"" : string.Empty;
                var heightAttr = heightMatch.Success ? $" height=\"{heightMatch.Groups[1].Value}\"" : string.Empty;

                // Sizes hint: use container width fallback
                var sizesAttr = " sizes=\"100vw\"";

                var picture =
              $"<picture class=\"article-image\">" +
              $"<source type=\"image/avif\" srcset=\"{avifUrl}\" />" +
              $"<img class=\"article-image__img\" src=\"{fallbackUrl}\" alt=\"{EscapeHtml(altText)}\" loading=\"lazy\" decoding=\"async\" fetchpriority=\"low\"{sizesAttr}{widthAttr}{heightAttr} />" +
              "</picture>";

                return picture;
            }

            // Non-Directus: return enhanced <img>
            var enhancedImg = $"<img{beforeSrc} src=\"{srcValue}\"{afterSrc}";
            if (!Regex.IsMatch(enhancedImg, @"\balt=", RegexOptions.IgnoreCase))
                enhancedImg = enhancedImg.Replace(">", $" alt=\"{EscapeHtml(altText)}\">");
            if (!Regex.IsMatch(enhancedImg, @"\bloading=", RegexOptions.IgnoreCase))
                enhancedImg = enhancedImg.Replace(">", " loading=\"lazy\">");
            if (!Regex.IsMatch(enhancedImg, @"\bdecoding=", RegexOptions.IgnoreCase))
                enhancedImg = enhancedImg.Replace(">", " decoding=\"async\">");
            if (!Regex.IsMatch(enhancedImg, @"\bclass=", RegexOptions.IgnoreCase))
                enhancedImg = enhancedImg.Replace(">", " class=\"article-image__img\">");
            else
                enhancedImg = Regex.Replace(enhancedImg, @"class\s*=\s*""([^""]*)""", match =>
            {
                var classes = match.Groups[1].Value;
                if (!Regex.IsMatch(classes, @"\barticle-image__img\b"))
                {
                    classes = $"{classes} article-image__img".Trim();
                }
                return $"class=\"{classes}\"";
            }, RegexOptions.IgnoreCase);

            // Ensure self-closing for XHTML - ish fragments
            if (!enhancedImg.EndsWith("/>"))
                enhancedImg = enhancedImg.TrimEnd('>') + " />";

            return enhancedImg;
        });
    }

    private static string EscapeHtml(string value)
      => value.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;");
}