using Npgsql;

namespace RealEase.Persistence.Context;

public static class DatabaseConnection
{
    public static string Configure(string connectionString, int? portOverride, bool disableClientPooling = false)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (portOverride.HasValue)
        {
            if (portOverride.Value is < 1 or > 65535)
                throw new ArgumentOutOfRangeException(nameof(portOverride));
            builder.Port = portOverride.Value;
        }
        if (disableClientPooling)
            builder.Pooling = false;
        return builder.ConnectionString;
    }
}
