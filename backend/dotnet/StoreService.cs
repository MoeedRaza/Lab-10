using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

public sealed class StoreService(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync()
    {
        using var resource = typeof(StoreService).Assembly.GetManifestResourceStream("Lootify.Api.StoreSchema.sql")
            ?? throw new InvalidOperationException("The storefront database schema is missing.");
        using var reader = new StreamReader(resource);
        var schema = await reader.ReadToEndAsync();

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        // Serialize schema creation when multiple API instances start together.
        await using var schemaLock = new NpgsqlCommand("SELECT pg_advisory_xact_lock(68194421)", connection);
        await schemaLock.ExecuteNonQueryAsync();
        await using var command = new NpgsqlCommand(schema, connection);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    public async Task<IReadOnlyList<Product>> GetProductsAsync()
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, game, name, category, price FROM products ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync();
        var products = new List<Product>();
        while (await reader.ReadAsync())
            products.Add(ReadProduct(reader));
        return products;
    }

    public async Task<Product?> GetProductAsync(int id)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, game, name, category, price FROM products WHERE id = @id");
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ReadProduct(reader) : null;
    }

    public async Task<Product> AddProductAsync(ProductInput input)
    {
        var category = input.Category.Trim();
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await InsertCategoryAsync(connection, category);

        await using var command = new NpgsqlCommand("""
            INSERT INTO products (game, name, category, price)
            VALUES (@game, @name, @category, @price)
            RETURNING id, game, name, category, price
            """, connection);
        command.Parameters.AddWithValue("game", input.Game.Trim());
        command.Parameters.AddWithValue("name", input.Name.Trim());
        command.Parameters.AddWithValue("category", category);
        command.Parameters.AddWithValue("price", input.Price);
        Product product;
        await using (var reader = await command.ExecuteReaderAsync())
        {
            await reader.ReadAsync();
            product = ReadProduct(reader);
        }
        await transaction.CommitAsync();
        return product;
    }

    public async Task<IReadOnlyList<string>> GetCategoriesAsync()
    {
        await using var command = dataSource.CreateCommand("SELECT name FROM categories ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync();
        var categories = new List<string>();
        while (await reader.ReadAsync())
            categories.Add(reader.GetString(0));
        return categories;
    }

    public async Task AddCategoryAsync(string name)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await InsertCategoryAsync(connection, name);
    }

    public async Task<long?> FindCartAsync(CartOwner owner)
    {
        if (owner.UserId is null && owner.GuestKey is null)
            return null;
        await using var command = dataSource.CreateCommand("""
            SELECT id FROM carts WHERE user_id = @userId OR guest_key = @guestKey
            """);
        AddOwnerParameters(command, owner);
        return (long?)await command.ExecuteScalarAsync();
    }

    public async Task<long> GetOrCreateCartAsync(CartOwner owner)
    {
        var existing = await FindCartAsync(owner);
        if (existing is long id)
            return id;

        await using var command = dataSource.CreateCommand("""
            INSERT INTO carts (user_id, guest_key) VALUES (@userId, @guestKey)
            ON CONFLICT DO NOTHING RETURNING id
            """);
        AddOwnerParameters(command, owner);
        if (await command.ExecuteScalarAsync() is long created)
            return created;
        // A concurrent request created the cart while this one was inserting.
        return (await FindCartAsync(owner))!.Value;
    }

    private static void AddOwnerParameters(NpgsqlCommand command, CartOwner owner)
    {
        command.Parameters.AddWithValue("userId", NpgsqlDbType.Integer, (object?)owner.UserId ?? DBNull.Value);
        command.Parameters.AddWithValue("guestKey", NpgsqlDbType.Uuid, (object?)owner.GuestKey ?? DBNull.Value);
    }

    public async Task<IReadOnlyList<CartItem>> GetCartAsync(long cartId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        return await ReadCartAsync(connection, cartId);
    }

    public async Task<CartResult> AddToCartAsync(long cartId, int productId, int quantity)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockCartAsync(connection, cartId);

        await using var findProduct = new NpgsqlCommand("SELECT id FROM products WHERE id = @productId", connection);
        findProduct.Parameters.AddWithValue("productId", productId);
        if (await findProduct.ExecuteScalarAsync() is null)
            return new CartResult([], "Product not found");

        await using var command = new NpgsqlCommand("""
            INSERT INTO cart_items (cart_id, product_id, quantity)
            VALUES (@cartId, @productId, @quantity)
            ON CONFLICT (cart_id, product_id) DO UPDATE
            SET quantity = cart_items.quantity + EXCLUDED.quantity
            WHERE cart_items.quantity::bigint + EXCLUDED.quantity <= 2147483647
            """, connection);
        command.Parameters.AddWithValue("productId", productId);
        command.Parameters.AddWithValue("quantity", quantity);
        command.Parameters.AddWithValue("cartId", cartId);
        if (await command.ExecuteNonQueryAsync() == 0)
            return new CartResult([], "Cart quantity is too large", StatusCodes.Status400BadRequest);

        var items = await ReadCartAsync(connection, cartId);
        await transaction.CommitAsync();
        return new CartResult(items);
    }

    public async Task<IReadOnlyList<CartItem>?> UpdateCartItemAsync(long cartId, int productId, int? quantity)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockCartAsync(connection, cartId);

        var sql = quantity is null
            ? "DELETE FROM cart_items WHERE cart_id = @cartId AND product_id = @productId"
            : "UPDATE cart_items SET quantity = @quantity WHERE cart_id = @cartId AND product_id = @productId";
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("cartId", cartId);
        command.Parameters.AddWithValue("productId", productId);
        if (quantity is int units)
            command.Parameters.AddWithValue("quantity", units);
        if (await command.ExecuteNonQueryAsync() == 0)
            return null;

        var items = await ReadCartAsync(connection, cartId);
        await transaction.CommitAsync();
        return items;
    }

    public async Task ClearCartAsync(long cartId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockCartAsync(connection, cartId);
        await ClearCartAsync(connection, cartId);
        await transaction.CommitAsync();
    }

    public async Task<IReadOnlyList<Order>> GetOrdersAsync(long cartId, int? orderId = null)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id, order_number, customer, items, subtotal, service_fee, total, status, created_at
            FROM orders
            WHERE cart_id = @cartId AND (@orderId IS NULL OR id = @orderId)
            ORDER BY id DESC
            """);
        command.Parameters.AddWithValue("cartId", cartId);
        command.Parameters.AddWithValue("orderId", NpgsqlDbType.Integer, (object?)orderId ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync();
        var orders = new List<Order>();
        while (await reader.ReadAsync())
        {
            orders.Add(new Order(
                reader.GetInt32(0), reader.GetInt32(1),
                JsonSerializer.Deserialize<CustomerInput>(reader.GetString(2), SnapshotJson)!,
                JsonSerializer.Deserialize<CartItem[]>(reader.GetString(3), SnapshotJson)!,
                reader.GetDecimal(4), reader.GetDecimal(5), reader.GetDecimal(6),
                reader.GetString(7), reader.GetDateTime(8)));
        }
        return orders;
    }

    public async Task<OrderResult> CreateOrderAsync(long cartId, CustomerInput customer)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockCartAsync(connection, cartId);

        var items = await ReadCartAsync(connection, cartId);
        if (items.Count == 0) return new OrderResult(null, "Cart is empty");

        var subtotal = items.Sum(item => item.Total);
        const decimal serviceFee = 100;
        const string status = "Pending";
        var total = subtotal + serviceFee;
        await using var command = new NpgsqlCommand("""
            WITH next_number AS (
                UPDATE carts
                SET last_order_number = last_order_number + 1
                WHERE id = @cartId
                RETURNING last_order_number
            )
            INSERT INTO orders (cart_id, order_number, customer, items, subtotal, service_fee, total, status)
            SELECT @cartId, last_order_number, @customer, @items, @subtotal, @serviceFee, @total, @status
            FROM next_number
            RETURNING id, order_number, created_at
            """, connection);
        command.Parameters.AddWithValue("customer", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(customer, SnapshotJson));
        command.Parameters.AddWithValue("cartId", cartId);
        command.Parameters.AddWithValue("items", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(items, SnapshotJson));
        command.Parameters.AddWithValue("subtotal", subtotal);
        command.Parameters.AddWithValue("serviceFee", serviceFee);
        command.Parameters.AddWithValue("total", total);
        command.Parameters.AddWithValue("status", status);
        Order order;
        await using (var reader = await command.ExecuteReaderAsync())
        {
            await reader.ReadAsync();
            order = new Order(reader.GetInt32(0), reader.GetInt32(1), customer, items, subtotal, serviceFee, total,
                status, reader.GetDateTime(2));
        }
        await ClearCartAsync(connection, cartId);
        await transaction.CommitAsync();
        return new OrderResult(order);
    }

    private static Product ReadProduct(NpgsqlDataReader reader) =>
        new(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetDecimal(4));

    private static async Task InsertCategoryAsync(NpgsqlConnection connection, string name)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO categories (name) VALUES (@name) ON CONFLICT (name_key) DO NOTHING", connection);
        command.Parameters.AddWithValue("name", name);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<IReadOnlyList<CartItem>> ReadCartAsync(NpgsqlConnection connection, long cartId)
    {
        await using var command = new NpgsqlCommand("""
            SELECT p.id, p.game, p.name, p.price, c.quantity
            FROM cart_items c JOIN products p ON p.id = c.product_id
            WHERE c.cart_id = @cartId
            ORDER BY c.id
            """, connection);
        command.Parameters.AddWithValue("cartId", cartId);
        await using var reader = await command.ExecuteReaderAsync();
        var items = new List<CartItem>();
        while (await reader.ReadAsync())
        {
            var price = reader.GetDecimal(3);
            var quantity = reader.GetInt32(4);
            items.Add(new CartItem(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), price,
                quantity, price * quantity));
        }
        return items;
    }

    private static async Task LockCartAsync(NpgsqlConnection connection, long cartId)
    {
        // Lock the owning cart even when it has no items.
        await using var command = new NpgsqlCommand("SELECT id FROM carts WHERE id = @cartId FOR UPDATE", connection);
        command.Parameters.AddWithValue("cartId", cartId);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ClearCartAsync(NpgsqlConnection connection, long cartId)
    {
        await using var command = new NpgsqlCommand("DELETE FROM cart_items WHERE cart_id = @cartId", connection);
        command.Parameters.AddWithValue("cartId", cartId);
        await command.ExecuteNonQueryAsync();
    }
}
