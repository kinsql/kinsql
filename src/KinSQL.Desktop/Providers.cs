using KinSQL.Core.Connections;
using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using KinSQL.Provider.Sqlite;

namespace KinSQL.Desktop;

/// <summary>The databases that this application knows. They are written here because nothing is loaded while it runs.</summary>
internal static class Providers
{
    public static IReadOnlyList<DatabaseProvider> All { get; } = [new MySqlProvider(), new PostgreSqlProvider(), new SqliteProvider()];

    public static DatabaseProvider Find(string id) => All.FirstOrDefault(provider => provider.Id == id) ?? throw new ArgumentException($"Unknown provider: {id}");

    public static bool Knows(string id) => All.Any(provider => provider.Id == id);
}
