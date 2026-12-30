using System.Text.Json;
using ContinenteSiga.McpServer.Auth;
using ContinenteSiga.McpServer.Client;
using ContinenteSiga.McpServer.Client.Models;
using ContinenteSiga.McpServer.Options;
using ContinenteSiga.McpServer.Tools;
using ModelContextProtocol.Protocol;

namespace ContinenteSiga.McpServer.Tests;

public sealed class McpToolsTests
{
    [Fact]
    public async Task GetShoppingListItemsAsync_ComputesEstimatedTotalUsingDiscountPricesAndMapsImageUrl()
    {
        var fakeClient = new FakeSigaClient
        {
            Items =
            [
                new SigaListItem
                {
                    Id = 1,
                    ProductId = "100",
                    RequestId = "req-1",
                    Name = "Leite Mimosa",
                    Quantity = 2,
                    ListPrice = 1.00m,
                    ListPriceDiscount = 0.85m,
                    IsInDiscount = true,
                    IsAvailable = true,
                    ImageUrl = "https://www.continente.pt/dw/image/leite.jpg"
                },
                new SigaListItem
                {
                    Id = 2,
                    ProductId = "200",
                    RequestId = "req-2",
                    Name = "Pão de Forma",
                    Quantity = 1,
                    ListPrice = 1.50m,
                    IsInDiscount = false,
                    IsAvailable = true
                }
            ]
        };

        var tools = new ShoppingListReadTools(fakeClient);
        var json = await tools.GetShoppingListItemsAsync(42);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(2, doc.RootElement.GetProperty("count").GetInt32());
        Assert.Equal(3.20m, doc.RootElement.GetProperty("estimated_total_eur").GetDecimal());
        Assert.Equal("https://www.continente.pt/dw/image/leite.jpg", doc.RootElement.GetProperty("items")[0].GetProperty("image_url").GetString());
    }

    [Fact]
    public async Task RemoveShoppingListItemAsync_AutoResolvesRequestIdByProductId()
    {
        var fakeClient = new FakeSigaClient
        {
            Items =
            [
                new SigaListItem
                {
                    Id = 1,
                    ProductId = "6879912",
                    RequestId = "abcdef0123456789abcdef0123456789",
                    Transcript = "Leite Continente",
                    Quantity = 1
                }
            ]
        };

        var tools = new ShoppingListWriteTools(fakeClient);
        var result = await tools.RemoveShoppingListItemAsync(listId: 42, productId: "6879912");
        Assert.False(result.IsError == true);

        var text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        using var doc = JsonDocument.Parse(text);

        Assert.True(doc.RootElement.GetProperty("removed").GetBoolean());
        Assert.Equal("abcdef0123456789abcdef0123456789", fakeClient.LastRemovedRequestId);
        Assert.Equal(0, doc.RootElement.GetProperty("remaining_active_items").GetInt32());
    }

    [Fact]
    public async Task RemoveShoppingListItemAsync_ReturnsIsErrorWhenNotFoundOrBlankProductId()
    {
        var fakeClient = new FakeSigaClient();
        var tools = new ShoppingListWriteTools(fakeClient);

        var notFound = await tools.RemoveShoppingListItemAsync(listId: 42, productId: "999999");
        Assert.True(notFound.IsError);
        var notFoundText = Assert.IsType<TextContentBlock>(notFound.Content[0]).Text;
        using var doc = JsonDocument.Parse(notFoundText);
        Assert.False(doc.RootElement.GetProperty("removed").GetBoolean());

        var blank = await tools.RemoveShoppingListItemAsync(listId: 42, productId: "   ");
        Assert.True(blank.IsError);
    }

    [Fact]
    public async Task SearchProductsAsync_FormatsProductResultsWithImageUrl()
    {
        var fakeClient = new FakeSigaClient
        {
            Products =
            [
                new SigaProduct
                {
                    ProductId = "6879912",
                    Name = "Leite UHT Meio Gordo Continente",
                    BrandName = "Continente",
                    ListPrice = 0.85m,
                    PriceUnit = 0.85m,
                    BaseUnit = "lt",
                    ImageUrl = "https://www.continente.pt/dw/image/6879912.jpg"
                }
            ]
        };

        var tools = new ProductSearchTools(fakeClient);
        var json = await tools.SearchProductsAsync("leite");
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(1, doc.RootElement.GetProperty("count").GetInt32());
        Assert.Equal("6879912", doc.RootElement.GetProperty("products")[0].GetProperty("product_id").GetString());
        Assert.Equal("https://www.continente.pt/dw/image/6879912.jpg", doc.RootElement.GetProperty("products")[0].GetProperty("image_url").GetString());
    }

    [Fact]
    public async Task GetFrequentProductsAsync_FiltersAccentInsensitiveAndHighlightsFeatured()
    {
        var fakeClient = new FakeSigaClient
        {
            Promos = new SigaPromosResponse
            {
                MyList = new Dictionary<string, List<SigaPromoProduct>>
                {
                    ["Mercearia Salgada"] =
                    [
                        new SigaPromoProduct { ProductId = "1", Name = "Arroz Basmati Continente", ListPrice = 1.99m, ImageUrl = "https://example.test/arroz.jpg", Category = new SigaCategory { Name = "Mercearia Salgada", Subcat = "arroz" } },
                        new SigaPromoProduct { ProductId = "2", Name = "Arroz Risotto Arbório Scotti", ListPrice = 2.79m, IsInDiscount = true, ListPriceDiscount = 2.29m, Category = new SigaCategory { Name = "Mercearia Salgada", Subcat = "arroz" } },
                        new SigaPromoProduct { ProductId = "3", Name = "Massa Esparguete Continente", ListPrice = 0.99m, Category = new SigaCategory { Name = "Mercearia Salgada", Subcat = "massas" } }
                    ]
                },
                Featured = new SigaPromosFeatured { MyList = ["1"] }
            }
        };

        var tools = new PersonalizedTools(fakeClient);
        var json = await tools.GetFrequentProductsAsync(query: "arroz");
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(3, doc.RootElement.GetProperty("total_frequent_products").GetInt32());
        Assert.Equal(2, doc.RootElement.GetProperty("matched_count").GetInt32());
        Assert.Equal("1", doc.RootElement.GetProperty("products")[0].GetProperty("product_id").GetString());
        Assert.True(doc.RootElement.GetProperty("products")[0].GetProperty("is_featured").GetBoolean());
        Assert.Equal("https://example.test/arroz.jpg", doc.RootElement.GetProperty("products")[0].GetProperty("image_url").GetString());

        var accentJson = await tools.GetFrequentProductsAsync(query: "arborio");
        using var accentDoc = JsonDocument.Parse(accentJson);
        Assert.Equal(1, accentDoc.RootElement.GetProperty("matched_count").GetInt32());
        Assert.Equal("2", accentDoc.RootElement.GetProperty("products")[0].GetProperty("product_id").GetString());
    }

    [Fact]
    public async Task GetMyOpportunitiesAsync_DeduplicatesAndFiltersPromotions()
    {
        var fakeClient = new FakeSigaClient
        {
            Promos = new SigaPromosResponse
            {
                Promotions = new Dictionary<string, List<SigaPromoProduct>>
                {
                    ["Mercearia Salgada"] =
                    [
                        new SigaPromoProduct
                        {
                            ProductId = "10",
                            Name = "Batata Frita Ondulada Ruffles",
                            ListPrice = 2.49m,
                            ListPriceDiscount = 1.89m,
                            IsInDiscount = true,
                            DirectDiscount = new SigaDirectDiscount
                            {
                                InDiscount = true,
                                ListPriceDiscount = 1.89m,
                                Details = new SigaDirectDiscountDetails { Value = 24.1m, Type = "Percentage" }
                            }
                        }
                    ]
                },
                Other = new Dictionary<string, List<SigaPromoProduct>>
                {
                    ["Mercearia Salgada"] =
                    [
                        new SigaPromoProduct { ProductId = "10", Name = "Batata Frita Ondulada Ruffles", IsInDiscount = true },
                        new SigaPromoProduct { ProductId = "11", Name = "Batata Frita Forno Lay's", ListPrice = 2.29m, ListPriceDiscount = 1.69m, IsInDiscount = true }
                    ]
                }
            }
        };

        var tools = new PersonalizedTools(fakeClient);
        var json = await tools.GetMyOpportunitiesAsync(query: "batata frita", includeOtherPromotions: true);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(2, doc.RootElement.GetProperty("matched_count").GetInt32());
        Assert.Equal("my_opportunities", doc.RootElement.GetProperty("promotions")[0].GetProperty("source").GetString());
        Assert.Equal("store_promotions", doc.RootElement.GetProperty("promotions")[1].GetProperty("source").GetString());
    }

    [Fact]
    public async Task GetCouponsAsync_FiltersByQuery()
    {
        var fakeClient = new FakeSigaClient
        {
            Coupons = new SigaCouponsResponse
            {
                Coupons =
                [
                    new SigaCoupon { VoucherId = "1", Brand = "CONTINENTE", Amount = "25", AmountType = "%", Description = "Em Batatas Fritas Embaladas", Order = 1 },
                    new SigaCoupon { VoucherId = "2", Brand = "CONTINENTE", Amount = "20", AmountType = "%", Description = "Em Marisco Fresco", Order = 2 }
                ]
            }
        };

        var tools = new PersonalizedTools(fakeClient);
        var json = await tools.GetCouponsAsync(query: "batatas");
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(2, doc.RootElement.GetProperty("total_coupons").GetInt32());
        Assert.Equal(1, doc.RootElement.GetProperty("matched_count").GetInt32());
        Assert.Equal("25", doc.RootElement.GetProperty("coupons")[0].GetProperty("amount").GetString());
    }

    [Fact]
    public async Task GetSessionStatusAsync_ReturnsStatusWithoutLeakingPathsOrTokens()
    {
        var store = new StaticStatusSessionStore(new SigaSessionStatus(
            Mode: "personal_account",
            IsAuthenticated: true,
            IsPersonalAccount: true,
            IsExpired: false,
            IsExpiringSoon: false,
            ExpiresAtUtc: DateTimeOffset.UtcNow.AddDays(10),
            RemainingHours: 240,
            HasInstallationId: true,
            SessionFilePath: "/home/secret-user/.continente-siga-mcp/session.json"));

        var tools = new SessionTools(
            store,
            new SigaRequestContext(),
            Microsoft.Extensions.Options.Options.Create(new SigaOptions { DefaultStoreId = 4, ReadOnly = true }));

        var json = await tools.GetSessionStatusAsync();
        Assert.DoesNotContain("/home/secret-user", json);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("personal_account", doc.RootElement.GetProperty("mode").GetString());
        Assert.True(doc.RootElement.GetProperty("is_personal_account").GetBoolean());
        Assert.Equal(4, doc.RootElement.GetProperty("default_store_id").GetInt32());
        Assert.True(doc.RootElement.GetProperty("read_only").GetBoolean());
    }

    private sealed class StaticStatusSessionStore(SigaSessionStatus status) : ISigaSessionStore
    {
        public Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) => Task.FromResult("tok");
        public Task<SigaSessionStatus> GetSessionStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(status);
        public Task<string> GetOrCreateInstallationIdAsync(CancellationToken cancellationToken = default) => Task.FromResult("inst");
        public Task<string> RegisterEphemeralInstallationIdAsync(CancellationToken cancellationToken = default) => Task.FromResult("inst-ephemeral");
        public Task<SigaSessionStatus> SavePersonalSessionAsync(string installationId, SigaTokenInfo token, CancellationToken cancellationToken = default) => Task.FromResult(status);
    }

    private sealed class FakeSigaClient : ISigaClient
    {
        public List<SigaListItem> Items { get; set; } = [];
        public List<SigaProduct> Products { get; set; } = [];
        public SigaPromosResponse Promos { get; set; } = new();
        public SigaCouponsResponse Coupons { get; set; } = new();
        public List<SigaReferenceStore> ReferenceStores { get; set; } = [];
        public string? LastRemovedRequestId { get; private set; }

        public Task<SigaListsResponse> GetListsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new SigaListsResponse());

        public Task<SigaShoppingList> CreateListAsync(string name, CancellationToken cancellationToken = default)
            => Task.FromResult(new SigaShoppingList { Id = 1, Name = name });

        public Task<SigaShoppingList> UpdateListAsync(long listId, string name, bool activate, CancellationToken cancellationToken = default)
            => Task.FromResult(new SigaShoppingList { Id = listId, Name = name, IsActive = activate });

        public Task<List<SigaListItem>> GetListItemsAsync(long listId, int? storeId = null, bool includeRemoved = false, CancellationToken cancellationToken = default)
            => Task.FromResult(Items);

        public Task<SigaListItem> AddItemToListAsync(long listId, string productId, string transcript, decimal quantity = 1, string quantityUnit = "un", CancellationToken cancellationToken = default)
            => Task.FromResult(new SigaListItem { Id = 99, ProductId = productId, Transcript = transcript, Quantity = quantity });

        public Task<List<SigaListItem>> RemoveItemFromListAsync(long listId, string productId, string requestId, string transcript, int? storeId = null, CancellationToken cancellationToken = default)
        {
            LastRemovedRequestId = requestId;
            return Task.FromResult(Items.Where(i => i.ProductId != productId).ToList());
        }

        public Task<List<SigaProduct>> SearchProductsAsync(string query, int? storeId = null, int maxResults = 15, CancellationToken cancellationToken = default)
            => Task.FromResult(Products);

        public Task<List<SigaSuggestion>> GetSearchSuggestionsAsync(string searchTerm, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<SigaSuggestion> { new() { Term = "Leite", Type = "transcript" } });

        public Task<SigaPromosResponse> GetPromosAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Promos);

        public Task<SigaCouponsResponse> GetCouponsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Coupons);

        public Task<List<SigaReferenceStore>> GetReferenceStoresAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(ReferenceStores);
    }
}
