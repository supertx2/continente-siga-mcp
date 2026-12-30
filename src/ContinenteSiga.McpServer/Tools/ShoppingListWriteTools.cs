using System.ComponentModel;
using System.Text.Json;
using ContinenteSiga.McpServer.Client;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ContinenteSiga.McpServer.Tools;

[McpServerToolType]
public sealed class ShoppingListWriteTools
{
    private static readonly JsonSerializerOptions OutputJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly ISigaClient _sigaClient;

    public ShoppingListWriteTools(ISigaClient sigaClient)
    {
        _sigaClient = sigaClient;
    }

    [McpServerTool(
        Name = "create_shopping_list",
        Title = "Create shopping list",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = true)]
    [Description("Creates a new Continente Siga shopping list with the given name.")]
    public async Task<string> CreateShoppingListAsync(
        [Description("Name for the new shopping list (e.g., 'Compras da Semana').")] string name,
        CancellationToken cancellationToken = default)
    {
        var created = await _sigaClient.CreateListAsync(name, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            id = created.Id,
            name = created.Name,
            is_active = created.IsActive,
            number_of_items = created.NumberOfItems,
            created_at = created.CreatedAt
        }, OutputJsonOptions);
    }

    [McpServerTool(
        Name = "update_shopping_list",
        Title = "Update shopping list",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Renames an existing Continente Siga shopping list and optionally sets it as the active list.")]
    public async Task<string> UpdateShoppingListAsync(
        [Description("Numeric ID of the shopping list to update.")] long listId,
        [Description("New name for the shopping list.")] string name,
        [Description("Whether to mark this list as the active shopping list (default: true).")] bool activate = true,
        CancellationToken cancellationToken = default)
    {
        var updated = await _sigaClient.UpdateListAsync(listId, name, activate, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            id = updated.Id,
            name = updated.Name,
            is_active = updated.IsActive,
            number_of_items = updated.NumberOfItems,
            updated_at = updated.UpdatedAt
        }, OutputJsonOptions);
    }

    [McpServerTool(
        Name = "add_shopping_list_item",
        Title = "Add item to shopping list",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = true)]
    [Description("Adds a Continente product to a shopping list. ALWAYS check get_frequent_products first by default when resolving user-requested items, and only fall back to search_products if no matching frequent product is found.")]
    public async Task<string> AddShoppingListItemAsync(
        [Description("Numeric ID of the target shopping list.")] long listId,
        [Description("Continente product ID (from get_frequent_products or search_products, e.g., '6879912').")] string productId,
        [Description("Display label / search transcript for the item (e.g., 'Leite UHT Meio Gordo Continente').")] string transcript,
        [Description("Quantity to add (default: 1).")] decimal quantity = 1,
        [Description("Unit for the quantity (default: 'un').")] string quantityUnit = "un",
        CancellationToken cancellationToken = default)
    {
        var added = await _sigaClient.AddItemToListAsync(listId, productId, transcript, quantity, quantityUnit, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            added = true,
            list_id = listId,
            item = new
            {
                id = added.Id,
                product_id = added.ProductId,
                request_id = added.RequestId,
                transcript = added.Transcript,
                quantity = added.Quantity,
                available = added.IsAvailable,
                image_url = added.ImageUrl,
                created_at = added.CreatedAt
            }
        }, OutputJsonOptions);
    }

    [McpServerTool(
        Name = "remove_shopping_list_item",
        Title = "Remove item from shopping list",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Removes an item from a Continente Siga shopping list. If requestId is omitted, the server automatically looks up the active item by productId.")]
    public async Task<CallToolResult> RemoveShoppingListItemAsync(
        [Description("Numeric ID of the shopping list.")] long listId,
        [Description("Continente product ID to remove.")] string productId,
        [Description("Optional 32-char request_id of the item. If omitted, it will be resolved automatically from the list.")] string? requestId = null,
        [Description("Optional item transcript. Used when requestId is provided directly.")] string? transcript = null,
        [Description("Optional Continente store ID.")] int? storeId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(productId))
        {
            return ErrorResult("productId is required.");
        }

        var trimmedProductId = productId.Trim();
        var resolvedRequestId = requestId;
        var resolvedTranscript = transcript;

        if (string.IsNullOrWhiteSpace(resolvedRequestId))
        {
            var currentItems = await _sigaClient.GetListItemsAsync(listId, storeId, includeRemoved: false, cancellationToken);
            var match = currentItems.FirstOrDefault(i =>
                string.Equals(i.ProductId, trimmedProductId, StringComparison.OrdinalIgnoreCase));

            if (match is null || string.IsNullOrWhiteSpace(match.RequestId))
            {
                return ErrorResult($"No active item with product_id '{trimmedProductId}' was found in list {listId}.");
            }

            resolvedRequestId = match.RequestId;
            resolvedTranscript ??= match.Transcript ?? match.Name ?? trimmedProductId;
        }

        var remaining = await _sigaClient.RemoveItemFromListAsync(
            listId,
            trimmedProductId,
            resolvedRequestId,
            resolvedTranscript ?? trimmedProductId,
            storeId,
            cancellationToken);

        var json = JsonSerializer.Serialize(new
        {
            removed = true,
            list_id = listId,
            product_id = trimmedProductId,
            request_id = resolvedRequestId,
            remaining_active_items = remaining.Count
        }, OutputJsonOptions);

        return new CallToolResult
        {
            IsError = false,
            Content = [new TextContentBlock { Text = json }]
        };
    }

    private static CallToolResult ErrorResult(string message)
    {
        var json = JsonSerializer.Serialize(new
        {
            removed = false,
            error = message
        }, OutputJsonOptions);

        return new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = json }]
        };
    }
}
