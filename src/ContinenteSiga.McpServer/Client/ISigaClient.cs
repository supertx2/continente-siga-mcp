using ContinenteSiga.McpServer.Client.Models;

namespace ContinenteSiga.McpServer.Client;

public interface ISigaClient
{
    Task<SigaListsResponse> GetListsAsync(CancellationToken cancellationToken = default);

    Task<SigaShoppingList> CreateListAsync(string name, CancellationToken cancellationToken = default);

    Task<SigaShoppingList> UpdateListAsync(long listId, string name, bool activate, CancellationToken cancellationToken = default);

    Task<List<SigaListItem>> GetListItemsAsync(long listId, int? storeId = null, bool includeRemoved = false, CancellationToken cancellationToken = default);

    Task<SigaListItem> AddItemToListAsync(
        long listId,
        string productId,
        string transcript,
        decimal quantity = 1,
        string quantityUnit = "un",
        CancellationToken cancellationToken = default);

    Task<List<SigaListItem>> RemoveItemFromListAsync(
        long listId,
        string productId,
        string requestId,
        string transcript,
        int? storeId = null,
        CancellationToken cancellationToken = default);

    Task<List<SigaProduct>> SearchProductsAsync(string query, int? storeId = null, int maxResults = 15, CancellationToken cancellationToken = default);

    Task<List<SigaSuggestion>> GetSearchSuggestionsAsync(string searchTerm, CancellationToken cancellationToken = default);

    Task<SigaPromosResponse> GetPromosAsync(CancellationToken cancellationToken = default);

    Task<SigaCouponsResponse> GetCouponsAsync(CancellationToken cancellationToken = default);

    Task<List<SigaReferenceStore>> GetReferenceStoresAsync(CancellationToken cancellationToken = default);
}
