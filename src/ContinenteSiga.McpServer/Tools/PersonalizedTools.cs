using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ContinenteSiga.McpServer.Client;
using ContinenteSiga.McpServer.Client.Models;
using ModelContextProtocol.Server;

namespace ContinenteSiga.McpServer.Tools;

[McpServerToolType]
public sealed class PersonalizedTools
{
    private static readonly JsonSerializerOptions OutputJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly ISigaClient _sigaClient;

    public PersonalizedTools(ISigaClient sigaClient)
    {
        _sigaClient = sigaClient;
    }

    [McpServerTool(
        Name = "get_frequent_products",
        Title = "Get frequent products",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Returns the user's frequently bought Continente products ('Produtos frequentes') with current prices and discounts. ALWAYS check this FIRST by default whenever the user asks to add items to their shopping list (even if they do not mention frequent products): if one frequent match exists, use its product_id; if multiple varieties match, ask the user which one they prefer; only fall back to search_products if nothing matches.")]
    public async Task<string> GetFrequentProductsAsync(
        [Description("Optional keyword filter in Portuguese (accent/case-insensitive), e.g. 'arroz', 'leite', 'batata frita'.")] string? query = null,
        [Description("Optional category filter (accent/case-insensitive substring), e.g. 'Laticínios', 'Mercearia Salgada'.")] string? category = null,
        [Description("If true, return only frequent products that are currently on promotion (default: false).")] bool onlyInDiscount = false,
        [Description("Maximum number of products to return (1–200, default: 30).")] int maxResults = 30,
        CancellationToken cancellationToken = default)
    {
        var limit = Math.Clamp(maxResults, 1, 200);
        var promos = await _sigaClient.GetPromosAsync(cancellationToken);
        var featuredIds = new HashSet<string>(promos.Featured?.MyList ?? [], StringComparer.OrdinalIgnoreCase);

        var allItems = FlattenSection(promos.MyList, "frequent_products", featuredIds);
        var availableCategories = promos.MyList.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

        var filtered = FilterProducts(allItems, query, category, onlyInDiscount)
            .OrderByDescending(x => x.IsFeatured)
            .ThenByDescending(x => x.Product.IsInDiscount)
            .ThenBy(x => x.Product.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();

        return JsonSerializer.Serialize(new
        {
            query,
            category_filter = category,
            only_in_discount = onlyInDiscount,
            total_frequent_products = allItems.Count,
            matched_count = filtered.Count,
            available_categories = availableCategories,
            products = filtered.Select(FormatProduct)
        }, OutputJsonOptions);
    }

    [McpServerTool(
        Name = "get_my_opportunities",
        Title = "Get my opportunities",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Returns personalized Continente promotions ('Minhas oportunidades') and optionally general store promotions, with regular prices, promotional prices, discount percentages, and validity dates. Use this to answer questions like 'What chips or pizza are in promotion?' (search using Portuguese terms like 'batata frita', 'snacks', 'pizza').")]
    public async Task<string> GetMyOpportunitiesAsync(
        [Description("Optional keyword filter in Portuguese (accent/case-insensitive), e.g. 'batata frita', 'pizza', 'cerveja', 'snacks'.")] string? query = null,
        [Description("Optional category filter (accent/case-insensitive substring), e.g. 'Congelados', 'Sumos, Cervejas e Água'.")] string? category = null,
        [Description("Include general Continente store promotions alongside personalized opportunities (default: true).")] bool includeOtherPromotions = true,
        [Description("Maximum number of promotions to return (1–200, default: 30).")] int maxResults = 30,
        CancellationToken cancellationToken = default)
    {
        var limit = Math.Clamp(maxResults, 1, 200);
        var promos = await _sigaClient.GetPromosAsync(cancellationToken);
        var featuredPromoIds = new HashSet<string>(promos.Featured?.Promotions ?? [], StringComparer.OrdinalIgnoreCase);
        var featuredOtherIds = new HashSet<string>(promos.Featured?.Other ?? [], StringComparer.OrdinalIgnoreCase);

        var combined = new List<PromoEntry>();
        var seenProductIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in FlattenSection(promos.Promotions, "my_opportunities", featuredPromoIds))
        {
            var key = entry.Product.ProductId ?? Guid.NewGuid().ToString("N");
            if (seenProductIds.Add(key))
            {
                combined.Add(entry);
            }
        }

        if (includeOtherPromotions)
        {
            foreach (var entry in FlattenSection(promos.Other, "store_promotions", featuredOtherIds))
            {
                var key = entry.Product.ProductId ?? Guid.NewGuid().ToString("N");
                if (seenProductIds.Add(key))
                {
                    combined.Add(entry);
                }
            }
        }

        var availableCategories = combined
            .Select(x => x.CategoryName)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var filtered = FilterProducts(combined, query, category, onlyInDiscount: false)
            .OrderByDescending(x => x.Source == "my_opportunities")
            .ThenByDescending(x => x.IsFeatured)
            .ThenByDescending(x => x.Product.DirectDiscount?.Details?.Value ?? 0m)
            .ThenBy(x => x.Product.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();

        return JsonSerializer.Serialize(new
        {
            query,
            category_filter = category,
            include_other_promotions = includeOtherPromotions,
            total_promotions = combined.Count,
            matched_count = filtered.Count,
            available_categories = availableCategories,
            promotions = filtered.Select(FormatProduct)
        }, OutputJsonOptions);
    }

    [McpServerTool(
        Name = "get_coupons",
        Title = "Get Cartão Continente coupons",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Returns active personal Cartão Continente coupons (discount percentage/value, brand, description, and validity dates). Useful alongside get_my_opportunities when checking promotions.")]
    public async Task<string> GetCouponsAsync(
        [Description("Optional keyword filter (accent/case-insensitive), e.g. 'batatas fritas', 'marisco', 'natal'.")] string? query = null,
        CancellationToken cancellationToken = default)
    {
        var response = await _sigaClient.GetCouponsAsync(cancellationToken);
        var tokens = TokenizeQuery(query);

        var filtered = response.Coupons
            .Where(c => tokens.Length == 0 || MatchesAllTokens(tokens, c.Description, c.Brand, c.VoucherType))
            .OrderBy(c => c.Order ?? int.MaxValue)
            .ToList();

        return JsonSerializer.Serialize(new
        {
            query,
            total_coupons = response.Coupons.Count,
            matched_count = filtered.Count,
            coupons = filtered.Select(c => new
            {
                voucher_id = c.VoucherId,
                brand = c.Brand,
                amount = c.Amount,
                amount_type = c.AmountType,
                description = c.Description,
                effective_date = c.EffectiveDate,
                expiry_date = c.ExpiryDate,
                voucher_type = c.VoucherType,
                is_cumulative = c.IsCumulative,
                limit_uses = c.NumLimitUses
            })
        }, OutputJsonOptions);
    }

    [McpServerTool(
        Name = "get_reference_stores",
        Title = "Get reference stores",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = true)]
    [Description("Returns the signed-in user's configured Continente reference stores (store_id, retail_store_id, name, type) for store-specific price lookups.")]
    public async Task<string> GetReferenceStoresAsync(CancellationToken cancellationToken = default)
    {
        var stores = await _sigaClient.GetReferenceStoresAsync(cancellationToken);
        return JsonSerializer.Serialize(new
        {
            count = stores.Count,
            stores = stores.Select(s => new
            {
                store_id = s.StoreId,
                retail_store_id = s.RetailStoreId,
                name = s.Name,
                type = s.Type
            })
        }, OutputJsonOptions);
    }

    private static List<PromoEntry> FlattenSection(
        Dictionary<string, List<SigaPromoProduct>> section,
        string source,
        HashSet<string> featuredIds)
    {
        var entries = new List<PromoEntry>();
        foreach (var (categoryKey, products) in section)
        {
            foreach (var product in products)
            {
                var catName = !string.IsNullOrWhiteSpace(product.Category?.Name) ? product.Category.Name : categoryKey;
                var isFeatured = !string.IsNullOrWhiteSpace(product.ProductId) && featuredIds.Contains(product.ProductId);
                entries.Add(new PromoEntry(product, catName, source, isFeatured));
            }
        }
        return entries;
    }

    private static IEnumerable<PromoEntry> FilterProducts(
        IEnumerable<PromoEntry> items,
        string? query,
        string? category,
        bool onlyInDiscount)
    {
        var queryTokens = TokenizeQuery(query);
        var categoryNorm = NormalizeText(category);

        foreach (var entry in items)
        {
            var p = entry.Product;
            if (onlyInDiscount && !p.IsInDiscount && p.DirectDiscount?.InDiscount != true)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(categoryNorm))
            {
                var catHaystack = NormalizeText($"{entry.CategoryName} {p.Category?.Subcat}");
                if (!catHaystack.Contains(categoryNorm, StringComparison.Ordinal))
                {
                    continue;
                }
            }

            if (queryTokens.Length > 0 && !MatchesAllTokens(
                    queryTokens,
                    p.Name,
                    p.BrandName,
                    entry.CategoryName,
                    p.Category?.Subcat,
                    p.ShortDescription,
                    p.Transcript))
            {
                continue;
            }

            yield return entry;
        }
    }

    private static object FormatProduct(PromoEntry entry)
    {
        var p = entry.Product;
        var discountPrice = p.DirectDiscount?.ListPriceDiscount ?? p.ListPriceDiscount;
        var isDiscounted = p.IsInDiscount || p.DirectDiscount?.InDiscount == true;
        var pricePerUnit = isDiscounted
            ? (p.DirectDiscount?.PriceUnitDiscount ?? p.PriceUnitDiscount ?? p.PriceUnit)
            : p.PriceUnit;

        return new
        {
            product_id = p.ProductId,
            name = p.Name,
            brand = p.BrandName,
            short_description = p.ShortDescription,
            source = entry.Source,
            is_featured = entry.IsFeatured,
            list_price = p.ListPrice,
            discount_price = discountPrice,
            is_in_discount = isDiscounted,
            discount_value = p.DirectDiscount?.Details?.Value,
            discount_type = p.DirectDiscount?.Details?.Type,
            discount_start_date = p.DirectDiscount?.Details?.StartDate,
            discount_end_date = p.DirectDiscount?.Details?.EndDate,
            price_per_unit = pricePerUnit,
            base_unit = p.BaseUnit,
            unit = p.Unit,
            unit_quantity = p.UnitQuantity,
            category = entry.CategoryName,
            subcategory = p.Category?.Subcat,
            image_url = p.ImageUrl,
            eans = p.EanList
        };
    }

    private static string[] TokenizeQuery(string? query)
    {
        var normalized = NormalizeText(query);
        if (string.IsNullOrEmpty(normalized)) return [];
        return normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static bool MatchesAllTokens(string[] tokens, params string?[] fields)
    {
        var haystack = NormalizeText(string.Join(' ', fields.Where(f => !string.IsNullOrWhiteSpace(f))));
        return tokens.All(t => haystack.Contains(t, StringComparison.Ordinal));
    }

    internal static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var decomposed = input.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private sealed record PromoEntry(SigaPromoProduct Product, string CategoryName, string Source, bool IsFeatured);
}
