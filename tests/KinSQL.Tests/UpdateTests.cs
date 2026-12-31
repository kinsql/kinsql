using System.Security.Cryptography;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using Velopack;
using Velopack.Locators;
using Velopack.Logging;
using Velopack.Sources;
using Xunit;

namespace KinSQL.Tests;

/// <summary>Which version is offered, without the network and without installing anything.</summary>
public sealed class UpdateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");

    public UpdateTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Finding.Delete(_folder);

    [Theory]
    [InlineData("0.1.0-alpha.1", "0.1.0-alpha.1 0.1.0-alpha.2", "0.1.0-alpha.2")]
    [InlineData("0.1.0-alpha.2", "0.1.0-alpha.1 0.1.0-alpha.2 0.1.0-beta.1", "0.1.0-beta.1")]
    [InlineData("0.1.0-alpha.9", "0.1.0-alpha.9 0.1.0-alpha.10", "0.1.0-alpha.10")]
    [InlineData("0.1.0-beta.2", "0.1.0-beta.2 0.1.0-rc.1", "0.1.0-rc.1")]
    [InlineData("0.1.0-rc.1", "0.1.0-alpha.2 0.1.0-beta.1 0.1.0-rc.1 0.1.0", "0.1.0")]
    [InlineData("0.1.0", "0.1.0-rc.2 0.1.0 0.2.0-alpha.1", "0.2.0-alpha.1")]
    [InlineData("0.1.0", "0.1.0-beta.1 0.1.0", "")]
    [InlineData("0.1.0-alpha.2", "0.1.0-alpha.1", "")]
    public async Task OffersTheNextVersion(string installed, string published, string expected)
    {
        var source = new Shelf(published.Split(' '));
        var updates = new Updates(new Settings(), () => new UpdateManager(source, null, new TestVelopackLocator("KinSQL.Desktop", installed, _folder)));
        Assert.True(updates.IsInstalled);
        Assert.Equal(0, source.Asked);
        await updates.FindAsync();
        Assert.Equal((expected.Length > 0 ? UpdateState.Found : UpdateState.IsLast, expected), (updates.State, updates.Found));
    }

    [Fact]
    public void SaysTheWholeVersion()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+(-(alpha|beta|rc)\.\d+)?$", Updates.Version);
        Assert.StartsWith(Updates.Version, Updates.Build);
        // Whoever tries a preview hears about the next one.
        Assert.Equal(Updates.IsPreview, new Settings().UsesPreviews);
        Assert.False(Settings.Read("""{"UsesPreviews":false}""").UsesPreviews);
        Assert.False(new Settings().ChecksUpdates);
    }

    private sealed class Shelf(string[] versions) : IUpdateSource
    {
        public int Asked { get; private set; }

        public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
        {
            Asked++;
            return Task.FromResult(new VelopackAssetFeed
            {
                Assets = [.. versions.Select(version => new VelopackAsset
                {
                    PackageId = "KinSQL.Desktop",
                    Version = SemanticVersion.Parse(version),
                    Type = VelopackAssetType.Full,
                    FileName = $"KinSQL.Desktop-{version}-{channel}-full.nupkg",
                    SHA256 = Convert.ToHexString(SHA256.HashData([])),
                })],
            });
        }

        public Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default) => throw new NotSupportedException();
    }
}
