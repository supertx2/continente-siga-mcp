using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ContinenteSiga.McpServer.Client.Models;

// --- Flexible JSON converters for Continente's loose PHP-style JSON types ---

public sealed class FlexibleStringConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number => reader.TryGetInt64(out var l)
                ? l.ToString(CultureInfo.InvariantCulture)
                : reader.GetDecimal().ToString(CultureInfo.InvariantCulture),
            JsonTokenType.True => "true",
            JsonTokenType.False => "false",
            JsonTokenType.Null => null,
            _ => throw new JsonException($"Unexpected token {reader.TokenType} when reading string.")
        };
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else writer.WriteStringValue(value);
    }
}

public sealed class FlexibleBoolConverter : JsonConverter<bool>
{
    public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.True => true,
            JsonTokenType.False => false,
            JsonTokenType.Number => reader.TryGetInt64(out var l) && l != 0,
            JsonTokenType.String => reader.GetString() is { } s &&
                                    (s.Equals("1", StringComparison.OrdinalIgnoreCase) ||
                                     s.Equals("true", StringComparison.OrdinalIgnoreCase)),
            JsonTokenType.Null => false,
            _ => false
        };
    }

    public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options)
        => writer.WriteBooleanValue(value);
}

public sealed class FlexibleDecimalConverter : JsonConverter<decimal?>
{
    public override decimal? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.Number => reader.GetDecimal(),
            JsonTokenType.String => decimal.TryParse(
                reader.GetString(),
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out var d) ? d : null,
            _ => null
        };
    }

    public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else writer.WriteNumberValue(value.Value);
    }
}

public sealed class FlexibleEanListConverter : JsonConverter<List<string>>
{
    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var result = new List<string>();
        if (reader.TokenType == JsonTokenType.Null)
        {
            return result;
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException($"Expected array for ean_list, got {reader.TokenType}.");
        }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                if (reader.GetString() is { Length: > 0 } ean) result.Add(ean);
            }
            else if (reader.TokenType == JsonTokenType.StartArray)
            {
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType == JsonTokenType.String && reader.GetString() is { Length: > 0 } nested)
                    {
                        result.Add(nested);
                    }
                }
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var ean in value)
        {
            writer.WriteStringValue(ean);
        }
        writer.WriteEndArray();
    }
}

// --- Session & Auth DTOs ---

public sealed class SigaSessionFile
{
    [JsonPropertyName("installation_id")]
    public string? InstallationId { get; set; }

    [JsonPropertyName("phpsessid")]
    public string? PhpSessId { get; set; }

    [JsonPropertyName("account_authenticated")]
    public bool? AccountAuthenticated { get; set; }

    [JsonPropertyName("token")]
    public SigaTokenInfo? Token { get; set; }
}

public sealed class SigaTokenInfo
{
    [JsonPropertyName("scheme")]
    public string Scheme { get; set; } = "Bearer";

    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    [JsonPropertyName("expire_in")]
    public long? ExpireIn { get; set; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }
}

public sealed class SigaInstallRequest
{
    [JsonPropertyName("version")]
    public required string Version { get; init; }

    [JsonPropertyName("platform")]
    public string Platform { get; init; } = "Android";

    [JsonPropertyName("device_id")]
    public required string DeviceId { get; init; }
}

public sealed class SigaInstallResponse
{
    [JsonPropertyName("installation_id")]
    public string? InstallationId { get; set; }

    [JsonPropertyName("token")]
    public JsonElement? Token { get; set; }

    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; set; }
}

public sealed class SigaActivateContinenteRequest
{
    [JsonPropertyName("authorization_code")]
    public required string AuthorizationCode { get; init; }

    [JsonPropertyName("code_verifier")]
    public required string CodeVerifier { get; init; }

    [JsonPropertyName("installation_id")]
    public required string InstallationId { get; init; }
}

public sealed class SigaActivateContinenteResponse
{
    [JsonPropertyName("token")]
    public SigaTokenInfo? Token { get; set; }
}

public sealed class SigaAnonLoginRequest
{
    [JsonPropertyName("installation_id")]
    public required string InstallationId { get; init; }

    [JsonPropertyName("metadata")]
    public Dictionary<string, object> Metadata { get; init; } = [];
}

public sealed class SigaAnonLoginResponse
{
    [JsonPropertyName("token")]
    public SigaTokenInfo? Token { get; set; }
}

// --- Shopping List DTOs ---

public sealed class SigaListsResponse
{
    [JsonPropertyName("lists")]
    public List<SigaShoppingList> Lists { get; set; } = [];

    [JsonPropertyName("current_page")]
    public int CurrentPage { get; set; } = 1;

    [JsonPropertyName("has_next")]
    public bool HasNext { get; set; }
}

public sealed class SigaShoppingList
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("is_active")]
    [JsonConverter(typeof(FlexibleBoolConverter))]
    public bool IsActive { get; set; }

    [JsonPropertyName("number_of_items")]
    public int NumberOfItems { get; set; }

    [JsonPropertyName("total")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? Total { get; set; }

    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public string? UpdatedAt { get; set; }
}

public sealed class SigaCreateListRequest
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }
}

public sealed class SigaUpdateListRequest
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("activate")]
    public bool Activate { get; init; }
}

// --- List Items & Merge DTOs ---

public sealed class SigaMergeRequest
{
    [JsonPropertyName("client_now_clock")]
    public required string ClientNowClock { get; init; }

    [JsonPropertyName("last_read")]
    public string LastRead { get; init; } = "1970-01-01T00:00:00.000Z";

    [JsonPropertyName("items")]
    public List<SigaMergeItemMutation> Items { get; init; } = [];

    [JsonPropertyName("placeholders")]
    public List<object> Placeholders { get; init; } = [];

    [JsonPropertyName("offlines")]
    public List<object> Offlines { get; init; } = [];

    [JsonPropertyName("acks")]
    public List<object> Acks { get; init; } = [];

    [JsonPropertyName("selected_stores")]
    public List<int> SelectedStores { get; init; } = [];
}

public sealed class SigaMergeItemMutation
{
    [JsonPropertyName("event_date")]
    public required string EventDate { get; init; }

    [JsonPropertyName("product_id")]
    public required string ProductId { get; init; }

    [JsonPropertyName("transcript")]
    public required string Transcript { get; init; }

    [JsonPropertyName("request_id")]
    public required string RequestId { get; init; }

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; init; }

    [JsonPropertyName("quantity_unit")]
    public decimal QuantityUnit { get; init; }

    [JsonPropertyName("input_unit_quantity")]
    public decimal InputUnitQuantity { get; init; }
}

public sealed class SigaMergeResponse
{
    [JsonPropertyName("items")]
    public List<SigaListItem> Items { get; set; } = [];
}

public sealed class SigaCategory
{
    [JsonPropertyName("id")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("subcat")]
    public string? Subcat { get; set; }
}

public sealed class SigaListItem
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("request")]
    public string? RequestId { get; set; }

    [JsonPropertyName("product_id")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? ProductId { get; set; }

    [JsonPropertyName("quantity")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? Quantity { get; set; }

    [JsonPropertyName("isAvailable")]
    [JsonConverter(typeof(FlexibleBoolConverter))]
    public bool IsAvailable { get; set; }

    [JsonPropertyName("transcript")]
    public string? Transcript { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("brand_name")]
    public string? BrandName { get; set; }

    [JsonPropertyName("ean_list")]
    [JsonConverter(typeof(FlexibleEanListConverter))]
    public List<string> EanList { get; set; } = [];

    [JsonPropertyName("short_description")]
    public string? ShortDescription { get; set; }

    [JsonPropertyName("unit")]
    public string? Unit { get; set; }

    [JsonPropertyName("unit_quantity")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? UnitQuantity { get; set; }

    [JsonPropertyName("base_unit")]
    public string? BaseUnit { get; set; }

    [JsonPropertyName("list_price")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? ListPrice { get; set; }

    [JsonPropertyName("price_unit")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? PriceUnit { get; set; }

    [JsonPropertyName("list_price_discount")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? ListPriceDiscount { get; set; }

    [JsonPropertyName("price_unit_discount")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? PriceUnitDiscount { get; set; }

    [JsonPropertyName("is_in_discount")]
    [JsonConverter(typeof(FlexibleBoolConverter))]
    public bool IsInDiscount { get; set; }

    [JsonPropertyName("discount_value")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? DiscountValue { get; set; }

    [JsonPropertyName("discount_type")]
    public string? DiscountType { get; set; }

    [JsonPropertyName("discount_start_date")]
    public string? DiscountStartDate { get; set; }

    [JsonPropertyName("discount_end_date")]
    public string? DiscountEndDate { get; set; }

    [JsonPropertyName("category")]
    public SigaCategory? Category { get; set; }

    [JsonPropertyName("url_low")]
    public string? ImageUrl { get; set; }

    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public string? UpdatedAt { get; set; }
}

public sealed class SigaAddItemRequest
{
    [JsonPropertyName("product_id")]
    public required string ProductId { get; init; }

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; init; } = 1;

    [JsonPropertyName("transcript")]
    public required string Transcript { get; init; }

    [JsonPropertyName("request_id")]
    public required string RequestId { get; init; }

    [JsonPropertyName("quantity_unit")]
    public string QuantityUnit { get; init; } = "un";

    [JsonPropertyName("input_unit_quantity")]
    public decimal? InputUnitQuantity { get; init; }

    [JsonPropertyName("conversion_ratio")]
    public decimal? ConversionRatio { get; init; }

    [JsonPropertyName("origin")]
    public string Origin { get; init; } = "text";
}

// --- Product Search & Autocomplete DTOs ---

public sealed class SigaSearchRequest
{
    [JsonPropertyName("value")]
    public required string Value { get; init; }

    [JsonPropertyName("type_search")]
    public string TypeSearch { get; init; } = "full";

    [JsonPropertyName("is_from_selfscan")]
    public bool IsFromSelfscan { get; init; }

    [JsonPropertyName("search_in_meta")]
    public bool SearchInMeta { get; init; } = true;

    [JsonPropertyName("origin")]
    public string Origin { get; init; } = "text";

    [JsonPropertyName("ingredient")]
    public bool Ingredient { get; init; }

    [JsonPropertyName("selected_stores")]
    public List<int> SelectedStores { get; init; } = [];
}

public sealed class SigaSearchBucket
{
    [JsonPropertyName("request")]
    public string? Request { get; set; }

    [JsonPropertyName("transcript")]
    public string? Transcript { get; set; }

    [JsonPropertyName("normalized_transcript")]
    public string? NormalizedTranscript { get; set; }

    [JsonPropertyName("store_to_search")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? StoreToSearch { get; set; }

    [JsonPropertyName("products")]
    public List<SigaProduct> Products { get; set; } = [];
}

public sealed class SigaProduct
{
    [JsonPropertyName("product_id")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? ProductId { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("brand_name")]
    public string? BrandName { get; set; }

    [JsonPropertyName("ean_list")]
    [JsonConverter(typeof(FlexibleEanListConverter))]
    public List<string> EanList { get; set; } = [];

    [JsonPropertyName("short_description")]
    public string? ShortDescription { get; set; }

    [JsonPropertyName("unit")]
    public string? Unit { get; set; }

    [JsonPropertyName("unit_quantity")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? UnitQuantity { get; set; }

    [JsonPropertyName("base_unit")]
    public string? BaseUnit { get; set; }

    [JsonPropertyName("list_price")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? ListPrice { get; set; }

    [JsonPropertyName("price_unit")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? PriceUnit { get; set; }

    [JsonPropertyName("list_price_discount")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? ListPriceDiscount { get; set; }

    [JsonPropertyName("price_unit_discount")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? PriceUnitDiscount { get; set; }

    [JsonPropertyName("is_in_discount")]
    [JsonConverter(typeof(FlexibleBoolConverter))]
    public bool IsInDiscount { get; set; }

    [JsonPropertyName("category")]
    public SigaCategory? Category { get; set; }

    [JsonPropertyName("url_low")]
    public string? ImageUrl { get; set; }
}

public sealed class SigaSuggestionRequest
{
    [JsonPropertyName("search_term")]
    public required string SearchTerm { get; init; }
}

public sealed class SigaSuggestion
{
    [JsonPropertyName("term")]
    public string Term { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string? Type { get; set; }
}

// --- Personalized Promotions, Frequent Products, Coupons & Reference Stores DTOs ---

public sealed class SigaPromosResponse
{
    [JsonPropertyName("my_list")]
    public Dictionary<string, List<SigaPromoProduct>> MyList { get; set; } = [];

    [JsonPropertyName("promotions")]
    public Dictionary<string, List<SigaPromoProduct>> Promotions { get; set; } = [];

    [JsonPropertyName("other")]
    public Dictionary<string, List<SigaPromoProduct>> Other { get; set; } = [];

    [JsonPropertyName("featured")]
    public SigaPromosFeatured? Featured { get; set; }
}

public sealed class SigaPromosFeatured
{
    [JsonPropertyName("my_list")]
    public List<string> MyList { get; set; } = [];

    [JsonPropertyName("promotions")]
    public List<string> Promotions { get; set; } = [];

    [JsonPropertyName("other")]
    public List<string> Other { get; set; } = [];
}

public sealed class SigaDirectDiscount
{
    [JsonPropertyName("in_discount")]
    [JsonConverter(typeof(FlexibleBoolConverter))]
    public bool InDiscount { get; set; }

    [JsonPropertyName("list_price_discount")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? ListPriceDiscount { get; set; }

    [JsonPropertyName("price_unit_discount")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? PriceUnitDiscount { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("details")]
    public SigaDirectDiscountDetails? Details { get; set; }
}

public sealed class SigaDirectDiscountDetails
{
    [JsonPropertyName("start_date")]
    public string? StartDate { get; set; }

    [JsonPropertyName("end_date")]
    public string? EndDate { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("value")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? Value { get; set; }
}

public sealed class SigaPromoProduct
{
    [JsonPropertyName("product_id")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? ProductId { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("brand_name")]
    public string? BrandName { get; set; }

    [JsonPropertyName("ean_list")]
    [JsonConverter(typeof(FlexibleEanListConverter))]
    public List<string> EanList { get; set; } = [];

    [JsonPropertyName("short_description")]
    public string? ShortDescription { get; set; }

    [JsonPropertyName("unit")]
    public string? Unit { get; set; }

    [JsonPropertyName("unit_quantity")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? UnitQuantity { get; set; }

    [JsonPropertyName("base_unit")]
    public string? BaseUnit { get; set; }

    [JsonPropertyName("list_price")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? ListPrice { get; set; }

    [JsonPropertyName("price_unit")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? PriceUnit { get; set; }

    [JsonPropertyName("list_price_discount")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? ListPriceDiscount { get; set; }

    [JsonPropertyName("price_unit_discount")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal? PriceUnitDiscount { get; set; }

    [JsonPropertyName("is_in_discount")]
    [JsonConverter(typeof(FlexibleBoolConverter))]
    public bool IsInDiscount { get; set; }

    [JsonPropertyName("directDiscount")]
    public SigaDirectDiscount? DirectDiscount { get; set; }

    [JsonPropertyName("category")]
    public SigaCategory? Category { get; set; }

    [JsonPropertyName("store")]
    public int? Store { get; set; }

    [JsonPropertyName("transcript")]
    public string? Transcript { get; set; }

    [JsonPropertyName("url_low")]
    public string? ImageUrl { get; set; }
}

public sealed class SigaCouponsResponse
{
    [JsonPropertyName("coupons")]
    public List<SigaCoupon> Coupons { get; set; } = [];
}

public sealed class SigaCoupon
{
    [JsonPropertyName("voucherId")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? VoucherId { get; set; }

    [JsonPropertyName("voucherType")]
    public string? VoucherType { get; set; }

    [JsonPropertyName("brand")]
    public string? Brand { get; set; }

    [JsonPropertyName("amount")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? Amount { get; set; }

    [JsonPropertyName("amountType")]
    public string? AmountType { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("effectiveDate")]
    public string? EffectiveDate { get; set; }

    [JsonPropertyName("expiryDate")]
    public string? ExpiryDate { get; set; }

    [JsonPropertyName("isCumulative")]
    [JsonConverter(typeof(FlexibleBoolConverter))]
    public bool IsCumulative { get; set; }

    [JsonPropertyName("numLimitUses")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? NumLimitUses { get; set; }

    [JsonPropertyName("order")]
    public int? Order { get; set; }
}

public sealed class SigaReferenceStore
{
    [JsonPropertyName("store_id")]
    public int StoreId { get; set; }

    [JsonPropertyName("retail_store_id")]
    public int RetailStoreId { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string? Type { get; set; }
}
