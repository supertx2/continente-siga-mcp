using System.Net;
using System.Text;
using ContinenteSiga.McpServer.Auth;
using ContinenteSiga.McpServer.Client;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContinenteSiga.McpServer.Tests;

public sealed class SigaClientTests
{
    [Fact]
    public async Task SearchProductsAsync_HandlesNumericProductIdAndNestedEanList()
    {
        const string json = """
        {
          "0": {
            "request": "abc",
            "transcript": "leite",
            "normalized_transcript": "leite",
            "store_to_search": "9",
            "products": [
              {
                "product_id": 6879912,
                "name": "Leite UHT Meio Gordo Continente",
                "brand_name": "Continente",
                "ean_list": [["5601312000000"]],
                "short_description": "emb. 1 lt",
                "unit": "lt",
                "unit_quantity": "1",
                "base_unit": "lt",
                "list_price": 0.85,
                "price_unit": 0.85,
                "list_price_discount": null,
                "price_unit_discount": null,
                "is_in_discount": "0",
                "category": { "id": "08080101", "name": "Laticínios", "subcat": "leite uht" }
              }
            ]
          },
          "total_num": 1
        }
        """;

        var client = CreateClient(_ => JsonResponse(json));
        var products = await client.SearchProductsAsync("leite");

        Assert.Single(products);
        Assert.Equal("6879912", products[0].ProductId);
        Assert.Equal("Leite UHT Meio Gordo Continente", products[0].Name);
        Assert.Equal(0.85m, products[0].ListPrice);
        Assert.False(products[0].IsInDiscount);
        Assert.Equal(["5601312000000"], products[0].EanList);
    }

    [Fact]
    public async Task GetListItemsAsync_FiltersOutSoftDeletedItemsByDefault()
    {
        const string json = """
        {
          "items": [
            {
              "id": 1,
              "request": "req-active",
              "product_id": "2210946",
              "quantity": 2,
              "isAvailable": true,
              "transcript": "Leite UHT",
              "name": "Leite UHT Meio Gordo Mimosa",
              "ean_list": ["5601049133992"],
              "list_price": 1.0,
              "list_price_discount": 0.9,
              "is_in_discount": "1",
              "discount_value": 10,
              "discount_type": "Percentage"
            },
            {
              "id": 2,
              "request": "req-removed",
              "product_id": "9999999",
              "quantity": 0,
              "isAvailable": true,
              "transcript": "Removido"
            }
          ]
        }
        """;

        var client = CreateClient(_ => JsonResponse(json));
        var items = await client.GetListItemsAsync(123456);

        Assert.Single(items);
        Assert.Equal("2210946", items[0].ProductId);
        Assert.True(items[0].IsInDiscount);
        Assert.Equal(0.9m, items[0].ListPriceDiscount);
        Assert.Equal(["5601049133992"], items[0].EanList);
    }

    [Fact]
    public async Task SigaAuthHandler_AttachesHeadersAndRetriesOnceOn401()
    {
        var sessionStore = new FakeSessionStore();
        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions());
        var attempts = 0;

        var inner = new StubHttpMessageHandler(req =>
        {
            attempts++;
            Assert.Equal("android", req.Headers.GetValues("X-APP-OS").Single());
            Assert.Equal("2.58.122", req.Headers.GetValues("X-APP-VERSION").Single());
            Assert.Equal("pt.continente.ContinenteSiga", req.Headers.GetValues("X-APP-ID").Single());
            Assert.Equal("fora de loja", req.Headers.GetValues("X-APP-LOCATION").Single());

            if (attempts == 1)
            {
                Assert.Equal("token-1", req.Headers.Authorization?.Parameter);
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            Assert.Equal("token-2", req.Headers.Authorization?.Parameter);
            return JsonResponse("""{"lists":[],"current_page":1,"has_next":false}""");
        });

        var authHandler = new SigaAuthHandler(sessionStore, options, NullLogger<SigaAuthHandler>.Instance)
        {
            InnerHandler = inner
        };

        using var httpClient = new HttpClient(authHandler) { BaseAddress = new Uri("https://ssv1lb.continentesiga.com") };
        var client = new SigaClient(httpClient, new StubHttpClientFactory(_ => JsonResponse("[]")), options);

        var lists = await client.GetListsAsync();
        Assert.Empty(lists.Lists);
        Assert.Equal(2, attempts);
        Assert.Equal(1, sessionStore.ForceRefreshCount);
    }

    [Fact]
    public async Task GetPromosAsync_ParsesMyListPromotionsOtherAndFeatured()
    {
        const string json = """
        {
          "my_list": {
            "Mercearia Salgada": [
              {
                "product_id": "2210946",
                "name": "Arroz Basmati Continente",
                "brand_name": "Continente",
                "ean_list": [["5601312000001"]],
                "list_price": 2.19,
                "list_price_discount": null,
                "is_in_discount": "0",
                "category": { "id": "0101", "name": "Mercearia Salgada", "subcat": "arroz" }
              }
            ]
          },
          "promotions": {
            "Mercearia Salgada": [
              {
                "product_id": "6468513",
                "name": "Batata Frita Ondulada Ruffles",
                "brand_name": "Ruffles",
                "ean_list": [["5601164874466"]],
                "list_price": 2.49,
                "list_price_discount": 1.89,
                "is_in_discount": "1",
                "directDiscount": {
                  "in_discount": true,
                  "list_price_discount": 1.89,
                  "price_unit_discount": 11.81,
                  "type": "direct",
                  "details": {
                    "start_date": "2026-12-01T02:00:00+00:00",
                    "end_date": "2027-01-05T01:59:59+00:00",
                    "type": "Percentage",
                    "value": 24.1
                  }
                },
                "category": { "id": "0202", "name": "Mercearia Salgada", "subcat": "batatas fritas" }
              }
            ]
          },
          "other": {},
          "featured": {
            "my_list": ["2210946"],
            "promotions": ["6468513"],
            "other": []
          }
        }
        """;

        var client = CreateClient(_ => JsonResponse(json));
        var promos = await client.GetPromosAsync();

        Assert.Single(promos.MyList["Mercearia Salgada"]);
        Assert.Equal("Arroz Basmati Continente", promos.MyList["Mercearia Salgada"][0].Name);
        Assert.Single(promos.Promotions["Mercearia Salgada"]);
        var promo = promos.Promotions["Mercearia Salgada"][0];
        Assert.True(promo.IsInDiscount);
        Assert.Equal(24.1m, promo.DirectDiscount?.Details?.Value);
        Assert.Contains("6468513", promos.Featured!.Promotions);
    }

    [Fact]
    public async Task GetCouponsAndReferenceStoresAsync_ParseExpectedFields()
    {
        const string couponsJson = """
        {
          "coupons": [
            {
              "voucherId": "10000001",
              "voucherType": "mailing",
              "brand": "CONTINENTE",
              "amount": "25",
              "amountType": "%",
              "description": "Em Batatas Fritas Embaladas",
              "effectiveDate": "2026/12/14 00:00:00",
              "expiryDate": "2026/12/31 23:59:00",
              "order": 1
            }
          ]
        }
        """;

        const string storesJson = """
        [
          { "store_id": 30460, "retail_store_id": 460, "name": "Continente Online", "type": "online" },
          { "store_id": 4, "retail_store_id": 1, "name": "Continente Matosinhos", "type": "checkin" }
        ]
        """;

        var client = CreateClient(req => req.RequestUri!.AbsolutePath == "/api/coupons"
            ? JsonResponse(couponsJson)
            : JsonResponse(storesJson));

        var coupons = await client.GetCouponsAsync();
        Assert.Single(coupons.Coupons);
        Assert.Equal("25", coupons.Coupons[0].Amount);
        Assert.Equal("%", coupons.Coupons[0].AmountType);

        var stores = await client.GetReferenceStoresAsync();
        Assert.Equal(2, stores.Count);
        Assert.Equal(4, stores[1].StoreId);
        Assert.Equal("Continente Matosinhos", stores[1].Name);
    }

    private static SigaClient CreateClient(Func<HttpRequestMessage, HttpResponseMessage> handler)
    {
        var httpClient = new HttpClient(new StubHttpMessageHandler(handler))
        {
            BaseAddress = new Uri("https://ssv1lb.continentesiga.com")
        };
        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions());
        return new SigaClient(httpClient, new StubHttpClientFactory(handler), options);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class FakeSessionStore : ISigaSessionStore
    {
        public int ForceRefreshCount { get; private set; }

        public Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
        {
            if (forceRefresh)
            {
                ForceRefreshCount++;
                return Task.FromResult("token-2");
            }
            return Task.FromResult("token-1");
        }

        public Task<SigaSessionStatus> GetSessionStatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new SigaSessionStatus("personal_account", true, true, false, false, DateTimeOffset.UtcNow.AddDays(10), 240, true, null));

        public Task<string> GetOrCreateInstallationIdAsync(CancellationToken cancellationToken = default)
            => Task.FromResult("fake-install-id");

        public Task<string> RegisterEphemeralInstallationIdAsync(CancellationToken cancellationToken = default)
            => Task.FromResult("fake-ephemeral-install-id");

        public Task<SigaSessionStatus> SavePersonalSessionAsync(string installationId, Client.Models.SigaTokenInfo token, CancellationToken cancellationToken = default)
            => GetSessionStatusAsync(cancellationToken);
    }
}
