# Lootify Manual Verification

These are manual API and browser checks for the ASP.NET Core storefront API. Start a fresh API process to reset its in-memory products, categories, cart, and orders.

## Setup

1. Install the .NET 8 SDK.
2. From `backend/dotnet/`, run `dotnet build` and `dotnet run --urls http://localhost:3000`.
3. From the repository root, run `python -m http.server 5500` and open `http://localhost:5500`.
4. Use `http://localhost:3000` as the API base URL in a REST client. Send JSON request bodies with `Content-Type: application/json`.

## API checks

| ID | Request | Expected result |
| --- | --- | --- |
| API-01 | `GET /products` | HTTP 200 and 11 seeded products. |
| API-02 | `GET /products/1` | Valorant product JSON with price 5490. |
| API-03 | `GET /products/999` | HTTP 404 with a JSON `error`. |
| API-04 | `POST /products` body `{"game":"Test Game","name":"Test Pack","category":"RPG","price":100}` | HTTP 201; product has a new ID. RPG is added to categories. |
| API-05 | `POST /products` with a missing name or non-positive price | HTTP 400 with a JSON `error`. |
| API-06 | `GET /categories` | HTTP 200 with FPS, MOBA, and Sports. |
| API-07 | `POST /categories` body `{"name":"RPG"}` | HTTP 201; RPG appears in `GET /categories`. |
| API-08 | `GET /cart` after restart | HTTP 200 and an empty array. |
| API-09 | `POST /cart` body `{"productId":1,"quantity":2}` | HTTP 201; cart has quantity 2 and line total 10980. |
| API-10 | Add product 1 with quantity 1 again | Quantity becomes 3 and line total is 16470. |
| API-11 | `POST /cart` body `{"productId":999,"quantity":1}` | HTTP 404 with a JSON `error`. |
| API-12 | `POST /orders` with valid customer object while cart is empty | HTTP 400; no order is created. |
| API-13 | Add a cart item, then post an order with customer fields | HTTP 201; server calculates totals, creates a Pending order, and clears the cart. |

Example order body:

```json
{
  "customer": {
    "firstName": "Sam",
    "lastName": "Player",
    "email": "sam@example.com",
    "lootifyUsername": "samplayer",
    "platform": "PC",
    "region": "Asia"
  }
}
```

## Frontend checks

| ID | Action | Expected result |
| --- | --- | --- |
| UI-01 | Visit `index.html`, `products.html`, `product.html`, `cart.html`, and `checkout.html` through the local server. | Pages load and retain the storefront layout. |
| UI-02 | Open `products.html` with the API running. | Live products and categories load; search and category filters work. |
| UI-03 | Add an item from a product card or detail page. | Success notice appears and cart data updates. |
| UI-04 | Open `cart.html` and then `checkout.html`. | Item quantity, line totals, subtotal, fee, and total display. |
| UI-05 | Submit checkout with valid customer details. | Success notice includes the order ID and cart becomes empty. |
| UI-06 | Stop the API and reload the marketplace. | Page remains available and shows an API unavailable notice. |

Authentication, payment processing, persistent database storage, and cart quantity editing/removal are not implemented in this lab API.
