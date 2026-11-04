using System.Text.Json;
using EnviroWatch.Ingestion.Worker.Domain;

namespace EnviroWatch.Ingestion.Worker.Adapters;

/// <summary>GET JSON với thông báo lỗi an toàn (chỉ host + mã HTTP, không bao giờ in URL/query).</summary>
internal static class HttpJson
{
    public static async Task<JsonDocument> GetAsync(HttpClient http, Uri url, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            throw new DataSourceException($"timeout after {http.Timeout.TotalSeconds:0.#}s calling {url.Host}", ex);
        }
        catch (HttpRequestException ex)
        {
            // Message của HttpRequestException không chứa query string, nhưng vẫn không nối URL vào.
            throw new DataSourceException($"network error calling {url.Host}: {ex.Message}", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new DataSourceException($"HTTP {(int)response.StatusCode} from {url.Host}");
            }

            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                throw new DataSourceException($"invalid JSON from {url.Host}", ex);
            }
        }
    }
}
