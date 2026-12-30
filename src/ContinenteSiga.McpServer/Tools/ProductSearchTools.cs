using System.ComponentModel;
using System.Text.Json;
using ContinenteSiga.McpServer.Client;
using ModelContextProtocol.Server;

namespace ContinenteSiga.McpServer.Tools;

[McpServerToolType]
public sealed class ProductSearchTools
{
    private static readonly JsonSerializerOptions OutputJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly ISigaClient _sigaClient;

    public ProductSearchTools(ISigaClient sigaClient)
    {
        _sigaClient = sigaClient;
    }

    [McpServerTool(
        Name = "search_products",
        Title = "Search products",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Searches the Continente product catalog and returns real-time store prices, discounts, package sizes, image URLs, and product IDs.")]
    public async Task<string> SearchProductsAsync(
        [Description("Search query in Portuguese or product/brand name (e.g., 'leite meio gordo', 'azeite virgem extra').")] string query,
        [Description("Optional Continente store ID for store-specific pricing (defaults to server configured store, e.g. 15).")] int? storeId = null,
        [Description("Maximum number of products to return (1–50, default: 15).")] int maxResults = 15,
        CancellationToken cancellationToken = default)
    {
        var products = await _sigaClient.SearchProductsAsync(query, storeId, maxResults, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            query,
            count = products.Count,
            products = products.Select(p => new
            {
                product_id = p.ProductId,
                name = p.Name,
                brand = p.BrandName,
                short_description = p.ShortDescription,
                list_price = p.ListPrice,
                discount_price = p.ListPriceDiscount,
                is_in_discount = p.IsInDiscount,
                price_per_unit = p.IsInDiscount && p.PriceUnitDiscount.HasValue ? p.PriceUnitDiscount : p.PriceUnit,
                base_unit = p.BaseUnit,
                unit = p.Unit,
                unit_quantity = p.UnitQuantity,
                category = p.Category?.Name,
                subcategory = p.Category?.Subcat,
                image_url = p.ImageUrl,
                eans = p.EanList
            })
        }, OutputJsonOptions);
    }

    [McpServerTool(
        Name = "autocomplete_products",
        Title = "Autocomplete products",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Returns Continente Siga search autocomplete suggestions for a partial search term.")]
    public async Task<string> AutocompleteProductsAsync(
        [Description("Partial search term to autocomplete (e.g., 'lei', 'azei').")] string searchTerm,
        CancellationToken cancellationToken = default)
    {
        var suggestions = await _sigaClient.GetSearchSuggestionsAsync(searchTerm, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            search_term = searchTerm,
            count = suggestions.Count,
            suggestions = suggestions.Select(s => new
            {
                term = s.Term,
                type = s.Type
            })
        }, OutputJsonOptions);
    }
}
