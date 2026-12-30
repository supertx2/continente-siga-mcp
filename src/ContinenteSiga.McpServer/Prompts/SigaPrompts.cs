using System.ComponentModel;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Server;

namespace ContinenteSiga.McpServer.Prompts;

[McpServerPromptType]
public sealed class SigaPrompts
{
    internal const string ShoppingListPlannerBody = """
        # Shopping List Planner (Continente Siga)

        Turn the user's shopping intent into an in-store Continente Siga shopping list using the **continente-siga-mcp** tools. A request to plan or suggest items authorizes read-only research; a request to add, rename, or remove items authorizes list modifications.

        ## Workflow

        1. **Check session & existing lists:** Call `list_shopping_lists` (and `get_reference_stores` if the user mentions a specific Continente Hiper, Modelo, or Bom Dia store). Read the target list with `get_shopping_list_items` (passing `storeId` when relevant) so you know what is already on the list and avoid adding duplicates. If personal-account calls fail due to an expired session, check `get_session_status` and share the sign-in hint.
        2. **Check frequent products first by default:** Whenever the user asks to add items (even if they don't mention frequent products), always call `get_frequent_products` in Portuguese first:
           - If a single frequent product clearly matches, propose its `product_id`.
           - If multiple frequent varieties match (e.g., Basmati vs. Arbório), list them with package sizes, unit prices (`€/kg`, `€/lt`), and promos, and ask the user which one they prefer.
           - Only fall back to `search_products` (using Portuguese terms and passing `storeId` for store-specific pricing) if no matching frequent product is found.
        3. **Check availability, offers & coupons:** Flag any item where `available` is `false`. Cross-check relevant categories with `get_my_opportunities` and `get_coupons` so the user sees active discounts, `€/kg` or `€/lt` unit prices, and expiry dates. Never assume a search result is exhaustive.
        4. **Confirm before mutating:** Show the proposed additions/removals, quantities, and estimated store total in EUR (`estimated_total_eur`), keeping planned items distinct from confirmed list changes. Apply edits with `add_shopping_list_item` / `remove_shopping_list_item` only when authorized (and skip write tools if read-only mode is enabled).

        For exact tool inputs and read-only behavior, see [docs/tools.md](https://github.com/supertx2/continente-siga-mcp/blob/main/docs/tools.md).
        """;

    internal const string PromoHunterBody = """
        # Promo Hunter (Continente Siga)

        Find the best active in-store deals for the user's Cartão Continente account using the **continente-siga-mcp** tools.

        ## Workflow

        1. **Gather offers in parallel:**
           - Call `get_frequent_products` with `onlyInDiscount: true` to spot discounts on items the user already buys regularly.
           - Call `get_my_opportunities` (using Portuguese keywords if the user asked about a specific category or item, e.g., "batata frita", "pizza", "azeite", "cerveja"). Keep `my_opportunities` (personalized) clearly distinguished from `store_promotions` (general store offers).
           - Call `get_coupons` to list active personal Cartão Continente coupons.
           - If personal endpoints fail because the ~13.3-day session expired, call `get_session_status` and tell the user how to re-authenticate; `search_products` still works without personal login.
        2. **Highlight real value:** Group results clearly by:
           - **Frequent items on sale:** regular price → promotional price, discount %, unit price (`€/kg`, `€/lt`, or `€/un`), and end date.
           - **Personalized opportunities & store promos:** prioritized by `my_opportunities` first, then `store_promotions`, noting `discount_end_date`.
           - **Active coupons:** discount amount/%, brand/category, expiry date, `is_cumulative` (whether stackable), and `limit_uses`.
        3. **Offer next step:** Ask which deals the user wants added to their active Continente Siga shopping list (checking existing items first to avoid duplicates, and skipping writes if read-only mode is enabled).

        For exact tool inputs and fields, see [docs/tools.md](https://github.com/supertx2/continente-siga-mcp/blob/main/docs/tools.md).
        """;

    [McpServerPrompt(Name = "shopping-list-planner")]
    [Description("Plan or update a weekly Continente Siga in-store shopping list using frequent products, promotions, and coupons.")]
    public static ChatMessage ShoppingListPlanner(
        [Description("Optional shopping notes, meals, or items to include (e.g. 'jantar de sábado + essenciais da semana').")] string? request = null)
    {
        var text = string.IsNullOrWhiteSpace(request)
            ? ShoppingListPlannerBody
            : $"{ShoppingListPlannerBody}\n\nUser request: {request.Trim()}";
        return new ChatMessage(ChatRole.User, text);
    }

    [McpServerPrompt(Name = "promo-hunter")]
    [Description("Find the best personalized Continente opportunities, discounted frequent products, and Cartão Continente coupons.")]
    public static ChatMessage PromoHunter(
        [Description("Optional focus category or item in Portuguese (e.g. 'azeite', 'snacks', 'congelados').")] string? focus = null)
    {
        var text = string.IsNullOrWhiteSpace(focus)
            ? PromoHunterBody
            : $"{PromoHunterBody}\n\nUser focus: {focus.Trim()}";
        return new ChatMessage(ChatRole.User, text);
    }
}
