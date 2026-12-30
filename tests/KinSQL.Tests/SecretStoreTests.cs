using KinSQL.Desktop.Storage;
using Xunit;

namespace KinSQL.Tests;

public class SecretStoreTests
{
    [Fact]
    public void KeepsAndForgetsASecret()
    {
        var store = SecretStore.ForThisSystem();
        // Where it has to be there, a store that does not work is an error.
        var isNeeded = Environment.GetEnvironmentVariable("KINSQL_TEST_SECRETS") == "1" || OperatingSystem.IsWindows();
        Assert.True(store.IsAvailable || !isNeeded);
        // In a server without a desktop there is none.
        if (!store.IsAvailable) Assert.Skip("This system has no store");
        var name = $"test-{Guid.NewGuid():N}";
        if (!store.Save(name, "first") && !isNeeded) Assert.Skip("The store of this system does not answer");
        try
        {
            Assert.Equal("first", store.Read(name));
            Assert.True(store.Save(name, "ñ 😀 \"'\\"));
            Assert.Equal("ñ 😀 \"'\\", store.Read(name));
            Assert.Null(store.Read(name + "2"));
        }
        finally
        {
            store.Delete(name);
        }
        Assert.Null(store.Read(name));
        store.Delete(name);
    }
}
