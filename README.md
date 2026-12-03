# Full Stack Web Development Lab 10

# Lootify Store

Lootify is a static game-credit storefront with an ASP.NET Core API. Products, categories, cart items, and orders are held in memory and reset whenever the API restarts.

## Run locally

Install the .NET 8 SDK. Start the API in one terminal:

```powershell
cd backend/dotnet
dotnet run --urls http://localhost:3000
```

In a second terminal from the repository root, serve the storefront:

```powershell
python -m http.server 5500
```

Open `http://localhost:5500`. Browser requests go to `http://localhost:3000`.

## Request pipeline

Requests pass through request logging, exception handling, endpoint routing, and CORS before route binding and validation. Handlers call the in-memory `StoreService`; ASP.NET Core serializes results as JSON. Errors return JSON with an `error` field.

## API routes

| Method | Route | Purpose |
| --- | --- | --- |
| GET / POST | `/products` | List products / add a product |
| GET | `/products/:id` | Get one product |
| GET / POST | `/categories` | List / add categories |
| GET / POST | `/cart` | View / add cart items |
| DELETE | `/cart` | Clear the cart |
| GET / POST | `/orders` | List orders / place an order from the cart |

See [TEST_CASES.md](TEST_CASES.md) for manual storefront checks and [DOTNET_IMPLEMENTATION_PLAN.md](DOTNET_IMPLEMENTATION_PLAN.md) for phases. `backend/src` contains the earlier NestJS implementation; `backend/dotnet` is the .NET API for the storefront.
