using MediTrack.Web.Data;
using MediTrack.Web.Models;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>All MongoDB queries for users live here, so controllers and services never touch the driver.</summary>
public class UserRepository : IUserRepository
{
    private readonly IMongoCollection<User> _users;

    public UserRepository(MongoDbContext context)
    {
        _users = context.Users;
    }

    public async Task<User?> GetByEmailAsync(string normalizedEmail) =>
        await _users.Find(u => u.Email == normalizedEmail).FirstOrDefaultAsync();

    public async Task<User?> GetByIdAsync(string id) =>
        await _users.Find(u => u.Id == id).FirstOrDefaultAsync();

    public Task<List<User>> GetByIdsAsync(IEnumerable<string> ids)
    {
        var valid = ids.Where(id => ObjectId.TryParse(id, out _)).Distinct().ToList();
        return valid.Count == 0
            ? Task.FromResult(new List<User>())
            : _users.Find(Builders<User>.Filter.In(u => u.Id, valid)).ToListAsync();
    }

    public Task<List<User>> SearchByRoleAsync(Role role, string? query, int limit)
    {
        var filter = Builders<User>.Filter.And(
            Builders<User>.Filter.Eq(u => u.Role, role),
            Builders<User>.Filter.Eq(u => u.IsActive, true));

        if (!string.IsNullOrWhiteSpace(query))
        {
            // Escape the user's text so characters like "." or "(" are matched literally.
            var pattern = new BsonRegularExpression(Regex.Escape(query.Trim()), "i");
            filter &= Builders<User>.Filter.Or(
                Builders<User>.Filter.Regex(u => u.Name, pattern),
                Builders<User>.Filter.Regex(u => u.Email, pattern));
        }

        return _users.Find(filter)
                     .SortBy(u => u.Name)
                     .Limit(limit)
                     .ToListAsync();
    }

    /// <summary>Throws MongoWriteException (DuplicateKey) if the email already exists.</summary>
    public Task CreateAsync(User user) => _users.InsertOneAsync(user);

    public async Task<bool> UpdateNameAsync(string userId, string name)
    {
        var result = await _users.UpdateOneAsync(u => u.Id == userId,
            Builders<User>.Update.Set(u => u.Name, name.Trim()));
        return result.ModifiedCount == 1 || result.MatchedCount == 1;
    }

    /// <summary>Saves only the fields the login process changes, so other edits are not overwritten.</summary>
    public Task UpdateAsync(User user)
    {
        var update = Builders<User>.Update
            .Set(u => u.PasswordHash, user.PasswordHash)
            .Set(u => u.FailedLoginCount, user.FailedLoginCount)
            .Set(u => u.LockoutEnd, user.LockoutEnd)
            .Set(u => u.LastLoginAt, user.LastLoginAt);

        return _users.UpdateOneAsync(u => u.Id == user.Id, update);
    }
}
