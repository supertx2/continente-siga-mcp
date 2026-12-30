using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ContinenteSiga.McpServer.Client.Models;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Options;

namespace ContinenteSiga.McpServer.Client;

public sealed class SigaClient : ISigaClient
{
    public const string SaytHttpClientName = "SigaSayt";
    private const int MaxNameLength = 200;
    private const int MaxQueryLength = 200;
    private const int MaxTranscriptLength = 300;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly SigaOptions _options;
    private readonly TimeProvider _timeProvider;

    public SigaClient(
        HttpClient httpClient,
        IHttpClientFactory httpClientFactory,
        IOptions<SigaOptions> options,
        TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient;
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<SigaListsResponse> GetListsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync("/api/lists", cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SigaListsResponse>(JsonOptions, cancellationToken)
               ?? new SigaListsResponse();
    }

    public async Task<SigaShoppingList> CreateListAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = ValidateLength(name.Trim(), MaxNameLength, nameof(name));
        var request = new SigaCreateListRequest { Name = trimmed };
        using var response = await _httpClient.PostAsJsonAsync("/api/lists", request, JsonOptions, cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SigaShoppingList>(JsonOptions, cancellationToken)
               ?? throw new InvalidOperationException("Empty response when creating shopping list.");
    }

    public async Task<SigaShoppingList> UpdateListAsync(long listId, string name, bool activate, CancellationToken cancellationToken = default)
    {
        ValidateListId(listId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = ValidateLength(name.Trim(), MaxNameLength, nameof(name));
        var request = new SigaUpdateListRequest { Name = trimmed, Activate = activate };
        using var response = await _httpClient.PutAsJsonAsync($"/api/lists/{listId}", request, JsonOptions, cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SigaShoppingList>(JsonOptions, cancellationToken)
               ?? throw new InvalidOperationException("Empty response when updating shopping list.");
    }

    public async Task<List<SigaListItem>> GetListItemsAsync(
        long listId,
        int? storeId = null,
        bool includeRemoved = false,
        CancellationToken cancellationToken = default)
    {
        ValidateListId(listId);
        var effectiveStoreId = ResolveStoreId(storeId);
        var nowIso = _timeProvider.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        var request = new SigaMergeRequest
        {
            ClientNowClock = nowIso,
            SelectedStores = [effectiveStoreId]
        };

        using var response = await _httpClient.PostAsJsonAsync($"/api/lists/{listId}/merge", request, JsonOptions, cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);

        var merge = await response.Content.ReadFromJsonAsync<SigaMergeResponse>(JsonOptions, cancellationToken)
                    ?? new SigaMergeResponse();

        return includeRemoved
            ? merge.Items
            : merge.Items.Where(i => (i.Quantity ?? 0) > 0).ToList();
    }

    public async Task<SigaListItem> AddItemToListAsync(
        long listId,
        string productId,
        string transcript,
        decimal quantity = 1,
        string quantityUnit = "un",
        CancellationToken cancellationToken = default)
    {
        ValidateListId(listId);
        ArgumentException.ThrowIfNullOrWhiteSpace(productId);
        ArgumentException.ThrowIfNullOrWhiteSpace(transcript);
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be greater than zero.");

        var request = new SigaAddItemRequest
        {
            ProductId = ValidateLength(productId.Trim(), 64, nameof(productId)),
            Quantity = quantity,
            Transcript = ValidateLength(transcript.Trim(), MaxTranscriptLength, nameof(transcript)),
            RequestId = GenerateRequestId(),
            QuantityUnit = string.IsNullOrWhiteSpace(quantityUnit) ? "un" : ValidateLength(quantityUnit.Trim(), 16, nameof(quantityUnit))
        };

        using var response = await _httpClient.PostAsJsonAsync($"/api/lists/{listId}/items", request, JsonOptions, cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SigaListItem>(JsonOptions, cancellationToken)
               ?? throw new InvalidOperationException("Empty response when adding item to shopping list.");
    }

    public async Task<List<SigaListItem>> RemoveItemFromListAsync(
        long listId,
        string productId,
        string requestId,
        string transcript,
        int? storeId = null,
        CancellationToken cancellationToken = default)
    {
        ValidateListId(listId);
        ArgumentException.ThrowIfNullOrWhiteSpace(productId);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var effectiveStoreId = ResolveStoreId(storeId);

        var nowIso = _timeProvider.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        var request = new SigaMergeRequest
        {
            ClientNowClock = nowIso,
            SelectedStores = [effectiveStoreId],
            Items =
            [
                new SigaMergeItemMutation
                {
                    EventDate = nowIso,
                    ProductId = ValidateLength(productId.Trim(), 64, nameof(productId)),
                    Transcript = transcript is null ? string.Empty : ValidateLength(transcript.Trim(), MaxTranscriptLength, nameof(transcript)),
                    RequestId = ValidateLength(requestId.Trim(), 64, nameof(requestId)),
                    Quantity = 0,
                    QuantityUnit = 0,
                    InputUnitQuantity = 0
                }
            ]
        };

        using var response = await _httpClient.PostAsJsonAsync($"/api/lists/{listId}/merge", request, JsonOptions, cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);

        var merge = await response.Content.ReadFromJsonAsync<SigaMergeResponse>(JsonOptions, cancellationToken)
                    ?? new SigaMergeResponse();

        return merge.Items.Where(i => (i.Quantity ?? 0) > 0).ToList();
    }

    public async Task<List<SigaProduct>> SearchProductsAsync(
        string query,
        int? storeId = null,
        int maxResults = 15,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var trimmedQuery = ValidateLength(query.Trim(), MaxQueryLength, nameof(query));
        var effectiveStoreId = ResolveStoreId(storeId);
        var limit = Math.Clamp(maxResults, 1, 50);

        var request = new SigaSearchRequest
        {
            Value = trimmedQuery,
            SelectedStores = [effectiveStoreId]
        };

        using var response = await _httpClient.PostAsJsonAsync("/api/search/v2", request, JsonOptions, cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var products = new List<SigaProduct>();
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object || !prop.Value.TryGetProperty("products", out _))
            {
                continue;
            }

            var bucket = prop.Value.Deserialize<SigaSearchBucket>(JsonOptions);
            if (bucket?.Products is { Count: > 0 })
            {
                products.AddRange(bucket.Products);
                if (products.Count >= limit)
                {
                    break;
                }
            }
        }

        return products.Take(limit).ToList();
    }

    public async Task<List<SigaSuggestion>> GetSearchSuggestionsAsync(string searchTerm, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(searchTerm);
        var trimmed = ValidateLength(searchTerm.Trim(), MaxQueryLength, nameof(searchTerm));

        if (string.IsNullOrWhiteSpace(_options.SaytApiKey))
        {
            var products = await SearchProductsAsync(trimmed, maxResults: 10, cancellationToken: cancellationToken);
            return products
                .Where(p => !string.IsNullOrWhiteSpace(p.Name))
                .Select(p => new SigaSuggestion { Term = p.Name!, Type = "product_search_fallback" })
                .DistinctBy(s => s.Term, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var saytClient = _httpClientFactory.CreateClient(SaytHttpClientName);
        var request = new SigaSuggestionRequest { SearchTerm = trimmed };
        using var response = await saytClient.PostAsJsonAsync("/search/get_suggestions", request, JsonOptions, cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<List<SigaSuggestion>>(JsonOptions, cancellationToken)
               ?? [];
    }

    public async Task<SigaPromosResponse> GetPromosAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync("/api/promos", new { }, JsonOptions, cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SigaPromosResponse>(JsonOptions, cancellationToken)
               ?? new SigaPromosResponse();
    }

    public async Task<SigaCouponsResponse> GetCouponsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync("/api/coupons", cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SigaCouponsResponse>(JsonOptions, cancellationToken)
               ?? new SigaCouponsResponse();
    }

    public async Task<List<SigaReferenceStore>> GetReferenceStoresAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync("/api/store/userReferenceStores", new { }, JsonOptions, cancellationToken);
        await EnsureSuccessWithBodyAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<SigaReferenceStore>>(JsonOptions, cancellationToken)
               ?? [];
    }

    private int ResolveStoreId(int? storeId)
    {
        if (storeId.HasValue && storeId.Value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(storeId), "storeId must be a positive integer.");
        }

        return storeId ?? _options.DefaultStoreId;
    }

    private static void ValidateListId(long listId)
    {
        if (listId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(listId), "listId must be a positive integer.");
        }
    }

    private static string ValidateLength(string value, int maxLength, string paramName)
    {
        if (value.Length > maxLength)
        {
            throw new ArgumentException($"{paramName} must be at most {maxLength} characters.", paramName);
        }

        return value;
    }

    private static string GenerateRequestId()
        => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    private static async Task EnsureSuccessWithBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;

        var statusCode = (int)response.StatusCode;
        if (statusCode >= 500)
        {
            throw new HttpRequestException(
                $"Continente Siga API returned an upstream server error ({statusCode} {response.ReasonPhrase}).",
                null,
                response.StatusCode);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var snippet = body.Length > 200 ? body[..200] + "..." : body;
        throw new HttpRequestException(
            $"Continente Siga API returned {statusCode} {response.ReasonPhrase}: {snippet}",
            null,
            response.StatusCode);
    }
}
