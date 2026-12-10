using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>
/// Pings the cluster when the app starts, so a wrong connection string fails immediately
/// with an explanation instead of on the first page that touches the database.
/// </summary>
public static class MongoConnectionCheck
{
    public static async Task VerifyAsync(MongoDbContext context, ILogger logger)
    {
        try
        {
            await context.PingAsync();
            logger.LogInformation("Connected to MongoDB ({Servers}), database '{Database}'.",
                context.ServerDescription, context.DatabaseName);
        }
        catch (Exception ex) when (IsAuthenticationFailure(ex))
        {
            throw new InvalidOperationException(
                $"MongoDB refused the login for {context.ServerDescription}. Check the user name and password in the " +
                "connection string, that the database user exists (Atlas: Security > Database Access), and that special " +
                "characters in the password are URL-encoded (@ becomes %40).", ex);
        }
        catch (TimeoutException ex)
        {
            throw new InvalidOperationException(
                $"Could not reach MongoDB at {context.ServerDescription}. For Atlas: add your current IP address under " +
                "Security > Network Access, check that the cluster is not paused, check the cluster address in the " +
                "connection string, and that your network allows outbound port 27017. For a local server: check that " +
                "mongod is running.", ex);
        }
        catch (MongoException ex)
        {
            throw new InvalidOperationException(
                $"MongoDB at {context.ServerDescription} returned an error during the startup check: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// A wrong password usually surfaces as a server-selection TimeoutException whose message
    /// describes the underlying MongoAuthenticationException, so check the whole chain.
    /// </summary>
    private static bool IsAuthenticationFailure(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is MongoAuthenticationException ||
                current.Message.Contains("MongoAuthenticationException", StringComparison.Ordinal) ||
                current.Message.Contains("Authentication failed", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("bad auth", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
