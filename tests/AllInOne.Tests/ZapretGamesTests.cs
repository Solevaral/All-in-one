using System.IO;
using AllInOne.Modules.Zapret;
using Xunit;

namespace AllInOne.Tests;

public sealed class ZapretGamesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aio-games-" + Guid.NewGuid().ToString("N"));
    private readonly ZapretFiles _files;
    private readonly ZapretGames _games;

    public ZapretGamesTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "program", "lists"));
        Directory.CreateDirectory(Path.Combine(_root, "program", "utils"));
        _files = new ZapretFiles(Path.Combine(_root, "program"));
        _files.SetIpsetMode(IpsetMode.None);
        _games = new ZapretGames(Path.Combine(_root, "data"));
        _games.LoadState();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string[] Lines(string file) =>
        _files.ReadUserList(file).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void BuiltinSetParses()
    {
        Assert.Contains(_games.Games, g => g.Id == "ubisoft");
        Assert.All(_games.Games, g => Assert.False(string.IsNullOrWhiteSpace(g.Name)));
    }

    [Fact]
    public void WardogsOnlyAddsItsLoginDomain()
    {
        const string domain = "live.wardogs.bulkhead.pragmaengine.com";
        var game = _games.Games.Single(g => g.Id == "wardogs");
        _games.Set(_files, game.Id, true);
        Assert.Contains(domain, Lines(ZapretGames.ListGeneralFile));
        Assert.Equal(GameFilterMode.Disabled, _files.ReadGameFilter().Mode);
        Assert.Equal(IpsetMode.None, _files.ReadIpsetMode());
        Assert.True(ZapretGames.IsSatisfied(ZapretGames.Read(_files), game));
        _games.Set(_files, game.Id, false);
        Assert.DoesNotContain(domain, Lines(ZapretGames.ListGeneralFile));
    }

    [Fact]
    public void UbisoftFixSetsModesAndExcludesAndUndoesThem()
    {
        _games.Set(_files, "ubisoft", true);
        Assert.Equal(GameFilterMode.All, _files.ReadGameFilter().Mode);
        Assert.Equal(IpsetMode.Any, _files.ReadIpsetMode());
        Assert.Contains("ubisoft.com", Lines(ZapretGames.ListExcludeFile));

        _games.Set(_files, "ubisoft", false);
        Assert.Equal(GameFilterMode.Disabled, _files.ReadGameFilter().Mode);
        Assert.Equal(IpsetMode.None, _files.ReadIpsetMode());
        Assert.DoesNotContain("ubisoft.com", Lines(ZapretGames.ListExcludeFile));
        Assert.Contains("domain.example.abc", Lines(ZapretGames.ListExcludeFile));
    }

    [Fact]
    public void UserLinesSurviveUnchecking()
    {
        _files.EnsureUserLists();
        _files.WriteUserList(ZapretGames.ListExcludeFile, "my.site\r\nubi.com");
        _games.Set(_files, "ubisoft", true);
        _games.Set(_files, "ubisoft", false);

        var lines = Lines(ZapretGames.ListExcludeFile);
        Assert.Contains("my.site", lines);
        Assert.Contains("ubi.com", lines);           // была до фикса — осталась
        Assert.DoesNotContain("uplay.com", lines);   // добавил фикс — убрана
    }

    [Fact]
    public void ManualModeChangeIsNotRolledBack()
    {
        _games.Set(_files, "ubisoft", true);
        _files.WriteGameFilter(_files.ReadGameFilter() with { Mode = GameFilterMode.Udp });
        _games.Set(_files, "ubisoft", false);
        Assert.Equal(GameFilterMode.Udp, _files.ReadGameFilter().Mode);
    }

    [Fact]
    public void StatePersists()
    {
        _games.Set(_files, "ubisoft", true);
        var again = new ZapretGames(Path.Combine(_root, "data"));
        again.LoadState();
        Assert.Contains("ubisoft", again.State.Enabled);
        again.Set(_files, "ubisoft", false);
        Assert.DoesNotContain("uplay.com", Lines(ZapretGames.ListExcludeFile));
        Assert.Equal(IpsetMode.None, _files.ReadIpsetMode());
    }

    [Theory]
    [InlineData("""{"schema":2,"games":[{"id":"x","name":"X","gameFilter":"bogus"}]}""")]
    [InlineData("""{"schema":2,"games":[{"id":"x","name":"X","listGeneral":["a b"]}]}""")]
    public void RejectsInvalidEntries(string json) => Assert.Empty(ZapretGames.Parse(json)!.Games);

    [Fact]
    public void RejectsUnknownSchema() => Assert.Null(ZapretGames.Parse("""{"schema":3,"games":[]}"""));

    [Fact]
    public void ManualSetupIsDetectedAndRemovedOnRequest()
    {
        _files.EnsureUserLists();
        _files.WriteUserList(ZapretGames.ListExcludeFile, "my.site\r\nubisoft.com\r\nubi.com\r\nuplay.com\r\nubisoftconnect.com\r\nubistatic.com");
        _files.WriteGameFilter(_files.ReadGameFilter() with { Mode = GameFilterMode.All });
        _files.SetIpsetMode(IpsetMode.Any);

        var game = _games.Games.Single(g => g.Id == "ubisoft");
        var now = ZapretGames.Read(_files);
        Assert.True(_games.IsOn(now, game));
        Assert.True(_games.IsManual(now, game));

        _games.RemoveManual(_files, game);
        var lines = Lines(ZapretGames.ListExcludeFile);
        Assert.Contains("my.site", lines);
        Assert.DoesNotContain("ubisoft.com", lines);
        Assert.Equal(GameFilterMode.Disabled, _files.ReadGameFilter().Mode);
        Assert.Equal(IpsetMode.None, _files.ReadIpsetMode());
        Assert.False(_games.IsOn(ZapretGames.Read(_files), game));
    }

    [Fact]
    public void PartialManualSetupIsNotOn()
    {
        _files.EnsureUserLists();
        _files.WriteUserList(ZapretGames.ListExcludeFile, "ubisoft.com");
        var game = _games.Games.Single(g => g.Id == "ubisoft");
        Assert.False(_games.IsOn(ZapretGames.Read(_files), game));
    }

    [Fact]
    public void HelpListsWhatTheFixSets()
    {
        var text = ZapretGames.Describe(_games.Games.Single(g => g.Id == "ubisoft"));
        Assert.Contains("Game Filter — TCP и UDP", text);
        Assert.Contains("ubisoft.com", text);
        Assert.Contains("TUN", text);
    }

    [Fact]
    public void ReadOnlyListIsStillWritten()
    {
        _files.EnsureUserLists();
        var path = Path.Combine(_files.Lists, ZapretGames.ListExcludeFile);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        _games.Set(_files, "ubisoft", true);
        Assert.Contains("ubisoft.com", Lines(ZapretGames.ListExcludeFile));
    }

    [Fact]
    public void LockedListGivesClearError()
    {
        _files.EnsureUserLists();
        var path = Path.Combine(_files.Lists, ZapretGames.ListExcludeFile);
        using var lockIt = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var ex = Assert.Throws<ZapretFileException>(() => _games.Set(_files, "ubisoft", true));
        Assert.Contains("занят другой программой", ex.Message);
    }

    [Fact]
    public void GameRemovedFromSetIsTurnedOffAndCleanedUp()
    {
        _files.EnsureUserLists();
        _games.Set(_files, "ubisoft", true);
        // Набор с GitHub без этой игры (только Elite).
        File.WriteAllText(Path.Combine(_root, "data", "games.v2.cache.json"),
            """{"schema":2,"games":[{"id":"elite","name":"Elite Dangerous","gameFilter":"udp","ipset":"any"}]}""");
        Assert.DoesNotContain(_games.Games, g => g.Id == "ubisoft");
        Assert.True(_games.Prune(_files));
        Assert.Empty(_games.State.Enabled);
        Assert.DoesNotContain("ubisoft.com", Lines(ZapretGames.ListExcludeFile));
        Assert.Equal(GameFilterMode.Disabled, _files.ReadGameFilter().Mode);
        Assert.False(_games.Prune(_files));
    }

    private string All => Path.Combine(_files.Lists, "ipset-all.txt");
    private const string First = "216.198.0.0/16";
    private const string Second = "216.244.0.0/16";

    [Fact]
    public void ApexWorksWithoutBackupAndRestoresDisabledMode()
    {
        var apex = _games.Games.Single(g => g.Id == "apex");
        Assert.Contains(First, ZapretGames.Describe(apex));
        _games.Set(_files, "apex", true);
        _games.Set(_files, "apex", true);
        Assert.Equal(GameFilterMode.Udp, _files.ReadGameFilter().Mode);
        Assert.Equal(IpsetMode.Loaded, _files.ReadIpsetMode());
        Assert.Equal(new[] { First, Second }, File.ReadAllLines(All).OrderBy(l => l).ToArray());
        Assert.Contains("ea.com", Lines(ZapretGames.ListExcludeFile));
        Assert.True(ZapretGames.IsSatisfied(ZapretGames.Read(_files), apex));
        _games.Set(_files, "apex", false);
        Assert.Equal(IpsetMode.None, _files.ReadIpsetMode());
        Assert.False(_files.HasIpsetBackup);
        Assert.DoesNotContain("ea.com", Lines(ZapretGames.ListExcludeFile));
    }

    [Fact]
    public void StoredAddressesSurviveRestartsAndOtherGames()
    {
        File.WriteAllLines(All + ".backup", new[] { "# custom", First, "192.0.2.1" });
        _games.Set(_files, "apex", true);
        _games.Set(_files, "ubisoft", true);
        Assert.Equal(IpsetMode.Any, _files.ReadIpsetMode());
        Assert.Empty(File.ReadAllText(All));
        Assert.Contains(Second, File.ReadAllLines(All + ".backup"));
        var again = new ZapretGames(Path.Combine(_root, "data"));
        again.LoadState();
        again.Set(_files, "ubisoft", false);
        Assert.Equal(IpsetMode.Loaded, _files.ReadIpsetMode());
        Assert.Equal(GameFilterMode.Udp, _files.ReadGameFilter().Mode);
        again.Set(_files, "apex", false);
        Assert.Equal(IpsetMode.None, _files.ReadIpsetMode());
        Assert.Equal(new[] { "# custom", First, "192.0.2.1" }, File.ReadAllLines(All + ".backup"));
    }

    [Fact]
    public void AnyKeepsEmptyMarkerAndCleansBackup()
    {
        _files.SetIpsetMode(IpsetMode.Any);
        _games.Set(_files, "apex", true);
        Assert.Empty(File.ReadAllText(All));
        Assert.Contains(First, File.ReadAllLines(All + ".backup"));
        _games.Set(_files, "apex", false);
        Assert.Equal(IpsetMode.Any, _files.ReadIpsetMode());
        Assert.False(_files.HasIpsetBackup);
    }

    [Fact]
    public void RefreshReappliesOnlyMissingNetworks()
    {
        File.WriteAllText(All, "192.0.2.1\r\n");
        _games.Set(_files, "apex", true);
        File.WriteAllLines(All, new[] { First, "192.0.2.2" });
        _games.OnIpsetUpdated(_files);
        Assert.Contains(Second, File.ReadAllLines(All));
        _games.Set(_files, "apex", false);
        Assert.Equal(new[] { First, "192.0.2.2" }, File.ReadAllLines(All));
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("203.0.113.113/32")]
    [InlineData("10.0.0.1/99")]
    [InlineData("10.0.0.1/24")]
    [InlineData("127.1")]
    public void RejectsInvalidIpsetAll(string entry)
    {
        var json = $$"""{"schema":2,"games":[{"id":"x","name":"X","ipset":"loaded","ipsetAll":["{{entry}}"]}]}""";
        Assert.Empty(ZapretGames.Parse(json)!.Games);
    }
}
