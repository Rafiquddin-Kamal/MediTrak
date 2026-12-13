using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IUserRepository
{
    Task<User?> GetByEmailAsync(string normalizedEmail);
    Task<User?> GetByIdAsync(string id);

    /// <summary>The users with the given ids (unknown ids are left out). Used to show names in lists.</summary>
    Task<List<User>> GetByIdsAsync(IEnumerable<string> ids);

    /// <summary>Active users with the given role whose name or email contains <paramref name="query"/> (case-insensitive).</summary>
    Task<List<User>> SearchByRoleAsync(Role role, string? query, int limit);
    Task CreateAsync(User user);
    Task UpdateAsync(User user);
    Task<bool> UpdateNameAsync(string userId, string name);
}
