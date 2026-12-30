---
name: promo-hunter
description: Find the best personalized Continente opportunities, discounted frequent products, and stackable Cartão Continente coupons.
---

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
