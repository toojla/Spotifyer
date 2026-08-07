using System.Net.Http.Json;

namespace Spotifyer.Cli;

/// <summary>Thin HTTP client over the Function endpoints. Base URL + optional function key.</summary>
public sealed class ApiClient
{
    private readonly HttpClient _http;

    public ApiClient(string baseUrl, string? functionKey)
    {
        _http = new HttpClient { BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/") };
        if (!string.IsNullOrEmpty(functionKey))
            _http.DefaultRequestHeaders.Add("x-functions-key", functionKey);
    }

    public Task<T?> GetAsync<T>(string path, CancellationToken ct) =>
        _http.GetFromJsonAsync<T>(path, ct);

    public async Task<TResp?> PostAsync<TReq, TResp>(string path, TReq body, CancellationToken ct)
    {
        var response = await _http.PostAsJsonAsync(path, body, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TResp>(ct);
    }

    public Task<HttpResponseMessage> PostRawAsync<TReq>(string path, TReq body, CancellationToken ct) =>
        _http.PostAsJsonAsync(path, body, ct);

    /// <summary>Raw GET for callers that need to inspect the status code (e.g. a friendly 404).</summary>
    public Task<HttpResponseMessage> GetRawAsync(string path, CancellationToken ct) =>
        _http.GetAsync(path, ct);
}