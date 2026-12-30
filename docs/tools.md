# Tool & Prompt Reference

All 13 tools declare MCP annotations (`title`, `readOnlyHint`, `destructiveHint`, `idempotentHint`, `openWorldHint`) so compatible clients can distinguish safe read calls from shopping list edits.

## Tools

| Tool | Personal Login | Modifies Lists | ReadOnly | Destructive | Inputs |
|---|---|---|---|---|---|
| `search_products` | No | No | Yes | No | `query`, `storeId?`, `maxResults` (1–50, default `15`) |
| `autocomplete_products` | No | No | Yes | No | `searchTerm` |
| `get_session_status` | No | No | Yes | No | — |
| `get_frequent_products` | Yes | No | Yes | No | `query?`, `category?`, `onlyInDiscount` (default `false`), `maxResults` (1–200, default `30`) |
| `get_my_opportunities` | Yes | No | Yes | No | `query?`, `category?`, `includeOtherPromotions` (default `true`), `maxResults` (1–200, default `30`) |
| `get_coupons` | Yes | No | Yes | No | `query?` |
| `get_reference_stores` | Yes | No | Yes | No | — |
| `list_shopping_lists` | Yes* | No | Yes | No | — |
| `get_shopping_list_items` | Yes* | No | Yes | No | `listId`, `storeId?` |
| `create_shopping_list` | Yes* | **Yes** | No | No | `name` |
| `update_shopping_list` | Yes* | **Yes** | No | No | `listId`, `name`, `activate` (default `true`) |
| `add_shopping_list_item` | Yes* | **Yes** | No | No | `listId`, `productId`, `transcript`, `quantity` (default `1`), `quantityUnit` (default `"un"`) |
| `remove_shopping_list_item` | Yes* | **Yes** | No | **Yes** | `listId`, `productId`, `requestId?`, `transcript?`, `storeId?` |

*\*Shopping list tools also work in anonymous device sessions, but lists only sync to your phone's Continente Siga app when signed in with your personal Cartão Continente account.*

When **read-only mode** (`SIGA_READ_ONLY=1` or `--read-only`) is enabled, the four tools marked **Yes** under **Modifies Lists** are omitted completely from the server.

## Built-in Prompts & Skills

The server exposes two MCP prompts whose bodies stay synchronized with the standalone `skills/` files:

| Prompt / Skill | Argument | Purpose |
|---|---|---|
| `shopping-list-planner` ([SKILL.md](../skills/shopping-list-planner/SKILL.md)) | `request?` | Plans or updates a weekly in-store shopping list using `get_frequent_products` for generic items, plus offers and estimated store totals. |
| `promo-hunter` ([SKILL.md](../skills/promo-hunter/SKILL.md)) | `focus?` | Cross-references discounted frequent items, `Minhas oportunidades`, and active Cartão Continente coupons. |

## Tool Notes

- **`search_products` / `get_frequent_products` / `get_my_opportunities` / `get_shopping_list_items`** return product prices (`list_price`, `discount_price`, `price_per_unit`, `base_unit`), `image_url`, category metadata, and EANs.
- **`remove_shopping_list_item`** automatically resolves `requestId` from the active list when omitted, and returns `isError: true` if the product is not found or `productId` is blank.
- **`get_session_status`** reports `mode`, `is_authenticated`, `is_personal_account`, `is_expired`, `expires_at_utc`, `remaining_hours`, `default_store_id`, `read_only`, and an actionable `sign_in_hint` — it **never** returns JWTs or local file paths.
