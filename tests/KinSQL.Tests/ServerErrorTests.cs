using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Storage;
using KinSQL.Provider.PostgreSql;
using Xunit;

namespace KinSQL.Tests;

public sealed class ServerErrorTests
{
    [Theory]
    [InlineData("select id, estdo from orders", "estdo", 0, 11)]
    [InlineData("select id, o.estdo from orders o", "o.estdo", 12, 13)]
    [InlineData("select estdo, estdo from orders", "estdo", 0, 7)]
    [InlineData("select 'estdo' from orders", "estdo", 0, -1)]
    public void FindsWhereTheNameIs(string sql, string name, int position, int start)
    {
        var place = new ServerError("", ErrorKind.MissingColumn, name) { Position = position }.Find(sql, PostgreSqlDialect.Instance.Syntax);
        Assert.Equal(start, place?.Start ?? -1);
        if (place != null) Assert.Equal("estdo", sql.Substring(place.Value.Start, place.Value.Length));
    }

    [Theory]
    [InlineData("estdo", "estado")]
    [InlineData("TOTAL_", "total")]
    [InlineData("customer", null)]
    [InlineData("i", null)]
    public void ProposesOnlyWhatLooksLikeAMistake(string name, string? expected) => Assert.Equal(expected, ServerError.Closest(name, ["id", "estado", "total", "created_at"]));

    [Theory]
    [InlineData("postgresql://me:p%40ss@db.example.com:6432/shop?sslmode=require", "postgresql", "db.example.com", 6432, "me", "shop", Encryption.Required, "p@ss")]
    [InlineData("postgres://me@localhost/shop", "postgresql", "localhost", 5432, "me", "shop", Encryption.Verified, "")]
    [InlineData("jdbc:mysql://127.0.0.1:3307/shop?user=me&password=x", "mysql", "127.0.0.1", 3307, "me", "shop", Encryption.Verified, "x")]
    [InlineData("mariadb://root@[::1]", "mysql", "::1", 3306, "root", "", Encryption.Verified, "")]
    [InlineData("sqlite:///C:/data/my%20shop.db", "sqlite", "", 0, "", "C:/data/my shop.db", Encryption.Required, "")]
    [InlineData("sqlite:///home/me/shop.db", "sqlite", "", 0, "", "/home/me/shop.db", Encryption.Required, "")]
    public void ReadsTheAddressOfAConnection(string text, string provider, string host, int port, string user, string database, Encryption encryption, string password)
    {
        var address = ConnectionAddress.Parse(text)!;
        var profile = address.Profile;
        Assert.Equal((provider, host, port, user, database, encryption, password), (profile.Provider, profile.Host, profile.Port, profile.User, profile.Database, profile.Encryption, address.Password));
        Assert.NotEmpty(profile.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("localhost")]
    [InlineData("https://example.com/shop")]
    [InlineData("sqlserver://db/shop")]
    public void RefusesWhatIsNotAnAddress(string text) => Assert.Null(ConnectionAddress.Parse(text));

    [Theory]
    [InlineData("1234567.50", "1.234.567,50")]
    [InlineData("-1234", "-1.234")]
    [InlineData("999", "999")]
    [InlineData("1e10", "1e10")]
    [InlineData("NaN", "NaN")]
    public void WritesNumbersForWhoReadsThem(string value, string shown)
    {
        Assert.Equal(shown, Numbers.Show(value, NumberFormat.PointAndComma));
        Assert.Equal(value, Numbers.Show(value, NumberFormat.AsInTheServer));
    }
}
