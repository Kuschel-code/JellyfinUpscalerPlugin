using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>Reads what the AI service itself says about a failed request.</summary>
    internal static class ServiceReply
    {
        /// <summary>
        /// FastAPI answers {"detail": "..."}. Anything else, such as the error page of a reverse
        /// proxy, is returned as it is. Null when the answer says nothing.
        /// </summary>
        public static async Task<string?> DetailAsync(HttpResponseMessage response, CancellationToken cancellationToken = default)
        {
            string body;
            try
            {
                body = await response.Content.ReadAsStringAsync(cancellationToken);
            }
            catch (HttpRequestException)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(body)) return null;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("detail", out var detail))
                    return Shorten(detail.ValueKind == JsonValueKind.String ? detail.GetString()! : detail.ToString());
            }
            catch (JsonException)
            {
                // Not JSON: the raw text is still more use than nothing.
            }
            return Shorten(body);
        }

        /// <summary>"HTTP 403: Invalid or missing API token"</summary>
        public static async Task<string> DescribeAsync(HttpResponseMessage response, CancellationToken cancellationToken = default)
        {
            var detail = await DetailAsync(response, cancellationToken);
            return $"HTTP {(int)response.StatusCode}" + (string.IsNullOrWhiteSpace(detail) ? string.Empty : $": {detail}");
        }

        private static string Shorten(string text) => text.Length > 500 ? text[..500] : text;
    }
}
