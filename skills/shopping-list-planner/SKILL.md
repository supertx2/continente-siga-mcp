---
name: shopping-list-planner
description: Plan or update a weekly Continente Siga in-store shopping list using the user's frequent products, active promotions, reference stores, and Cartão Continente coupons.
---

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
