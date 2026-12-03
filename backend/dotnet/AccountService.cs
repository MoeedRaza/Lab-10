using Microsoft.AspNetCore.Identity;
using Npgsql;

public sealed record StoreAccount(int Id, string Username);

public sealed class AccountService
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly IPasswordHasher<string> _hasher;
    private readonly string _missingAccountHash;

    public AccountService(NpgsqlDataSource dataSource, IPasswordHasher<string> hasher)
    {
        _dataSource = dataSource;
        _hasher = hasher;
        // Keep password verification work similar for known and unknown usernames.
        _missingAccountHash = hasher.HashPassword("", Guid.NewGuid().ToString());
    }

    public async Task<StoreAccount?> RegisterAsync(string username, string email, string password)
    {
        await using var command = _dataSource.CreateCommand("""
            INSERT INTO users (username, username_key, email, email_key, password_hash)
            VALUES (@username, @usernameKey, @email, @emailKey, @hash)
            ON CONFLICT DO NOTHING
            RETURNING id
            """);
        command.Parameters.AddWithValue("username", username);
        command.Parameters.AddWithValue("usernameKey", username.ToUpperInvariant());
        command.Parameters.AddWithValue("email", email);
        command.Parameters.AddWithValue("emailKey", email.ToUpperInvariant());
        command.Parameters.AddWithValue("hash", _hasher.HashPassword(username, password));
        return await command.ExecuteScalarAsync() is int id ? new StoreAccount(id, username) : null;
    }

    public async Task<StoreAccount?> LoginAsync(string username, string password)
    {
        await using var command = _dataSource.CreateCommand("""
            SELECT id, username, password_hash FROM users WHERE username_key = @usernameKey
            """);
        command.Parameters.AddWithValue("usernameKey", username.ToUpperInvariant());
        StoreAccount? account = null;
        var hash = _missingAccountHash;
        await using (var reader = await command.ExecuteReaderAsync())
        {
            if (await reader.ReadAsync())
            {
                account = new StoreAccount(reader.GetInt32(0), reader.GetString(1));
                hash = reader.GetString(2);
            }
        }

        var verification = _hasher.VerifyHashedPassword(account?.Username ?? "", hash, password);
        if (account is null || verification == PasswordVerificationResult.Failed)
            return null;

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            await using var update = _dataSource.CreateCommand(
                "UPDATE users SET password_hash = @hash WHERE id = @id AND password_hash = @oldHash");
            update.Parameters.AddWithValue("hash", _hasher.HashPassword(account.Username, password));
            update.Parameters.AddWithValue("id", account.Id);
            update.Parameters.AddWithValue("oldHash", hash);
            await update.ExecuteNonQueryAsync();
        }
        return account;
    }
}
