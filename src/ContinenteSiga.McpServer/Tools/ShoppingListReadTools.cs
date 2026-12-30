using System.ComponentModel;
using System.Text.Json;
using ContinenteSiga.McpServer.Client;
using ModelContextProtocol.Server;

namespace ContinenteSiga.McpServer.Tools;

[McpServerToolType]
public sealed class ShoppingListReadTools
{
    private static readonly JsonSerializerOptions OutputJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly ISigaClient _sigaClient;

    public ShoppingListReadTools(ISigaClient sigaClient)
    {
        _sigaClient = sigaClient;
    }

    [McpServerTool(
        Name = "list_shopping_lists",
        Title = "List shopping lists",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Lists all Continente Siga shopping lists for the current session, including list IDs, names, active status, and item counts.")]
    public async Task<string> ListShoppingListsAsync(CancellationToken cancellationToken = default)
    {
        var response = await _sigaClient.GetListsAsync(cancellationToken);
        return JsonSerializer.Serialize(new
        {
            count = response.Lists.Count,
            current_page = response.CurrentPage,
            has_next = response.HasNext,
            lists = response.Lists.Select(l => new
            {
                id = l.Id,
                name = l.Name,
                is_active = l.IsActive,
                number_of_items = l.NumberOfItems,
                total = l.Total,
                created_at = l.CreatedAt,
                updated_at = l.UpdatedAt
            })
        }, OutputJsonOptions);
    }

    [McpServerTool(
        Name = "get_shopping_list_items",
        Title = "Get shopping list items",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Reads active items in a Continente Siga shopping list, including current store prices, discounts, quantities, image URLs, and request IDs.")]
    public async Task<string> GetShoppingListItemsAsync(
        [Description("Numeric ID of the shopping list.")] long listId,
        [Description("Optional Continente store ID for pricing (defaults to server configured store, e.g. 15).")] int? storeId = null,
        CancellationToken cancellationToken = default)
    {
        var items = await _sigaClient.GetListItemsAsync(listId, storeId, includeRemoved: false, cancellationToken);
        var estimatedTotal = items.Sum(i =>
        {
            var unitPrice = i.IsInDiscount && i.ListPriceDiscount.HasValue
                ? i.ListPriceDiscount.Value
                : i.ListPrice ?? 0m;
            return unitPrice * (i.Quantity ?? 1m);
        });

        return JsonSerializer.Serialize(new
        {
            list_id = listId,
            count = items.Count,
            estimated_total_eur = Math.Round(estimatedTotal, 2),
            items = items.Select(i => new
            {
                id = i.Id,
                product_id = i.ProductId,
                request_id = i.RequestId,
                name = i.Name ?? i.Transcript,
                brand = i.BrandName,
                transcript = i.Transcript,
                quantity = i.Quantity,
                short_description = i.ShortDescription,
                available = i.IsAvailable,
                list_price = i.ListPrice,
                discount_price = i.ListPriceDiscount,
                is_in_discount = i.IsInDiscount,
                discount_value = i.DiscountValue,
                discount_type = i.DiscountType,
                price_per_unit = i.IsInDiscount && i.PriceUnitDiscount.HasValue ? i.PriceUnitDiscount : i.PriceUnit,
                base_unit = i.BaseUnit,
                category = i.Category?.Name,
                image_url = i.ImageUrl,
                eans = i.EanList
            })
        }, OutputJsonOptions);
    }
}
