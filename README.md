# Full Stack Web Development Lab 10

# Lootify Store

Lootify is a static game-credit storefront with an ASP.NET Core API. PostgreSQL stores accounts, products, categories, carts, and orders across API restarts.

## Run locally

Install the .NET 8 SDK and start your PostgreSQL server. Use the existing `project_db` database and the same host, port, username, and password you use for that server in pgAdmin 4. The database role needs permission to create tables on first run.

Set the connection string and start the API from the repository root:

```powershell
cd backend/dotnet
$env:ConnectionStrings__Store = 'Host=localhost;Port=5432;Database=project_db;Username=postgres;Password="your-postgresql-password"'
dotnet run --urls http://localhost:3000
```

On startup, the API creates or upgrades the tables and inserts any missing starter products and categories. In pgAdmin 4, refresh **project_db → Schemas → public → Tables** to see `users`, `products`, `categories`, `carts`, `cart_items`, and `orders`. Users have hashed passwords. Orders keep snapshots of customer details, purchased items, and prices.

In a second terminal from the repository root, serve the storefront:

```powershell
python -m http.server 5500
```

Open `http://localhost:5500`. Browser requests go to `http://localhost:3000`.

Use **Sign Up** to create an account and sign in automatically. The navbar shows your username and a **Sign Out** button. After signing out, use **Login** with your username and password.

Signed-in customers have their own cart and order history. Guests can shop and check out with a separate cart and order history tied to that browser. Use **Orders** in the navbar to see orders for the current account or guest browser. Orders placed before ownership was added remain available in pgAdmin. Any items from the old shared cart are preserved in `cart_items` under cart ID `0`.

Checkout and Order History show a number that starts at 1 for each account or guest browser. The API also returns the database order ID for direct lookups.

## Request pipeline

Requests pass through request logging, exception handling, endpoint routing, and CORS before route binding and validation. Handlers call `StoreService`, which reads and writes PostgreSQL. Checkout saves the order and clears the cart in one transaction. Errors return JSON with an `error` field.

## API routes

| Method | Route | Purpose |
| --- | --- | --- |
| GET / POST | `/products` | List products / add a product |
| GET | `/products/:id` | Get one product |
| GET / POST | `/categories` | List / add categories |
| GET / POST | `/cart` | View or add items in the current cart |
| PUT / DELETE | `/cart/:productId` | Set an item's quantity or remove it from the current cart |
| DELETE | `/cart` | Clear the current cart |
| GET / POST | `/orders` | List the current customer's orders or place an order from their cart |
| GET | `/orders/:id` | View one order belonging to the current customer |
| POST | `/auth/signup` | Create an account and sign in |
| POST | `/auth/login` | Sign in with username and password |
| GET | `/auth/me` | Read the current session username |
| POST | `/auth/logout` | Sign out |

See [TEST_CASES.md](TEST_CASES.md) for manual storefront checks. The storefront uses the .NET API in `backend/dotnet`. The earlier NestJS implementation lives in `backend/src`.
