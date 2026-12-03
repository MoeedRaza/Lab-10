# Lootify Manual Verification

These are manual API and browser checks for the ASP.NET Core storefront API. Use an empty test database to verify the exact starter data. Existing PostgreSQL data persists across API restarts.

## Setup

1. Install the .NET 8 SDK.
2. Set `ConnectionStrings__Store` as shown in [README.md](README.md). From `backend/dotnet/`, run `dotnet build` and `dotnet run --urls http://localhost:3000`.
3. From the repository root, run `python -m http.server 5500` and open `http://localhost:5500`.
4. Use `http://localhost:3000` as the API base URL in a REST client. Send JSON request bodies with `Content-Type: application/json`. Keep cookies enabled so successive requests use the same cart.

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
| API-08 | `DELETE /cart`, then `GET /cart` | HTTP 204, then HTTP 200 and an empty array. |
| API-09 | `POST /cart` body `{"productId":1,"quantity":2}` | HTTP 201; cart has quantity 2 and line total 10980. |
| API-10 | Add product 1 with quantity 1 again | Quantity becomes 3 and line total is 16470. |
| API-11 | `POST /cart` body `{"productId":999,"quantity":1}` | HTTP 404 with a JSON `error`. |
| API-12 | `POST /orders` with valid customer object while cart is empty | HTTP 400; no order is created. |
| API-13 | Add a cart item, then post an order with customer fields | HTTP 201; server calculates totals, creates a Pending order, and clears the cart. |
| API-14 | Run API-04, API-07, and API-13, then add an item to the cart and restart the API. | The added product, category, cart item, and order appear in their respective GET routes. Starter products and categories appear once each. |
| API-15 | Sign up with `POST /auth/signup` and a unique username, valid email, and password of at least 12 characters. Keep the response cookie. | HTTP 201. `GET /auth/me` with the cookie returns the username. The `users` row contains a password hash. |
| API-16 | Register with an existing username or email, then try logging in with an incorrect password. | HTTP 409 for the duplicate and HTTP 401 for the incorrect password. |
| API-17 | Log in with the correct password, call `POST /auth/logout` with `{}`, then call `GET /auth/me` using the same client. | HTTP 200, then HTTP 204, then HTTP 401. |
| API-18 | Create a cart as a guest. Change an item's quantity with `PUT /cart/1` and remove it with `DELETE /cart/1`. | Quantity changes and totals recalculate. The cart becomes empty after removal. |
| API-19 | Create orders using one account and one guest browser. Request both order IDs from another account or guest browser. | Each owner sees only its own orders. Requests for the other owner's order return HTTP 404. |
| API-20 | Submit two checkout requests concurrently against the same nonempty cart. | One order is saved. The other request returns HTTP 400 because the cart is empty. |
| API-21 | Start the updated API against a database containing rows from the shared-cart schema. | Existing orders remain in PostgreSQL. Existing shared cart items are stored under cart ID `0` and cannot be checked out from a new session. |
| API-22 | Place orders alternately as two accounts, restart the API, and then place a third order as the first account. | Each account starts at order number 1. Each subsequent order increments that account's number. The database IDs remain unique. |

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
| UI-07 | Submit Sign Up with mismatched passwords, then correct them. | The page reports the mismatch. After successful signup, the homepage shows your username and Sign Out. |
| UI-08 | Reload, sign out, and log back in. | The username persists through reload. The guest links return after sign-out. Correct credentials sign you back in. |
| UI-09 | Change a quantity in the cart and remove an item. Check out with the remaining item, then open Orders. | Totals update, checkout reports the saved order, and Orders shows its items, status, and total. |
