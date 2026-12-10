using System.Text;
using System.Text.RegularExpressions;

namespace AuxiliumSoftware.AuxiliumServices.API.Common.Utilities
{
    public static partial class FileUtilities
    {
        private static readonly IReadOnlySet<string> InlineMediaTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "application/pdf",
            "image/png",
            "image/jpeg",
            "image/gif",
            "image/webp",
            "image/bmp",
            "text/plain",
            "audio/mpeg",
            "audio/ogg",
            "audio/wav",
            "video/mp4",
            "video/webm",
        };

        [GeneratedRegex(@"^[a-z0-9][a-z0-9!#$&^_.+-]{0,126}/[a-z0-9][a-z0-9!#$&^_.+-]{0,126}$")]
        private static partial Regex MediaTypeRegex();



        public static (string ContentType, bool Inline) GetRenderContentType(string? storedContentType)
        {
            var mediaType = (storedContentType ?? string.Empty)
                .Split(';', 2)[0]
                .Trim()
                .ToLowerInvariant();

            if (!MediaTypeRegex().IsMatch(mediaType))
                return ("application/octet-stream", false);

            if (!InlineMediaTypes.Contains(mediaType))
                return (mediaType, false);

            return mediaType == "text/plain"
                ? ("text/plain; charset=utf-8", true)
                : (mediaType, true);
        }

        public static string BuildContentDisposition(bool inline, string? storedFilename)
        {
            var name = Path.GetFileName(storedFilename ?? string.Empty);

            var cleaned = new StringBuilder(name.Length);
            foreach (var c in name)
            {
                if (char.IsControl(c))
                    continue;
                cleaned.Append(char.IsWhiteSpace(c) ? ' ' : c);
            }

            name = cleaned.ToString().Trim();
            if (name.Length == 0)
                name = "file";

            var fallback = new StringBuilder(name.Length);
            foreach (var c in name)
            {
                fallback.Append(c is >= ' ' and <= '~' && c != '"' && c != '\\' && c != '%' ? c : '_');
            }

            var encoded = Uri.EscapeDataString(name);
            var type = inline ? "inline" : "attachment";

            return $"{type}; filename=\"{fallback}\"; filename*=UTF-8''{encoded}";
        }
    }
}
