using System.Reflection;

namespace ContinenteSiga.McpServer;

internal static class McpServerMetadata
{
    public const string ServerName = "continente-siga-mcp";

    public static string Version { get; } = ResolveVersion();

    public static string BuildServerInstructions(bool readOnly)
    {
        var instructions = """
            Continente Siga MCP connects you to the user's Continente Siga mobile app shopping lists, in-store prices, Produtos frequentes, Minhas oportunidades, and Cartão Continente coupons.

            Scope guardrail:
            - This server manages shopping lists and reads catalog prices, offers, and coupons only. It never touches Continente Pay, self-scan checkout, or payment endpoints.

            Recommended workflow:
            - Use Portuguese search terms for catalog and promo queries (e.g. "leite meio gordo", "batata frita", "azeite", "arroz").
            - Whenever the user asks to add items to a shopping list (even if they don't mention frequent products), ALWAYS call get_frequent_products FIRST. If one frequent product clearly matches, use its product_id; if several frequent varieties match, ask the user which one they prefer; only fall back to search_products if no matching frequent product is found.
            - For store-specific pricing, check get_reference_stores when the user mentions a specific store and pass its store_id to search_products or get_shopping_list_items.
            - When the user asks what is on promotion, combine get_my_opportunities and get_coupons.
            - Use get_session_status if authentication or expiry is unclear. Product search works even without a personal account login.
            - Built-in prompts are available: shopping-list-planner and promo-hunter.
            """;

        if (readOnly)
        {
            instructions += "\n\nRead-only mode is enabled: tools that create, rename, add, or remove shopping list items are disabled.";
        }

        return instructions;
    }

    private static string ResolveVersion()
    {
        var attr = typeof(McpServerMetadata).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(attr))
        {
            return "1.0.0";
        }

        var plusIndex = attr.IndexOf('+');
        return plusIndex > 0 ? attr[..plusIndex] : attr;
    }
}
