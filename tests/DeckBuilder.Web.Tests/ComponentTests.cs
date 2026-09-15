using Bunit;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Web.Components;
using DeckBuilder.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace DeckBuilder.Web.Tests;

public class UiTextTests
{
    [Fact]
    public void BothLanguagesHaveTheSameKeys()
    {
        var en = UiText.English.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        var pl = UiText.Polish.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.Equal(en, pl);
        Assert.All(UiText.English.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
        Assert.All(UiText.Polish.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
    }

    [Fact]
    public void FallsBackToEnglishForUnknownKeys()
    {
        Assert.Equal("Decks", UiText.Get("nav.decks", Language.En));
        Assert.Equal("Talie", UiText.Get("nav.decks", Language.Pl));
        Assert.Equal("no.such.key", UiText.Get("no.such.key", Language.Pl));
    }
}

public class ComponentTests : BunitContext, IAsyncLifetime
{
    public ComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<AppState>();
        Services.AddSingleton<UiText>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor registers services that only implement IAsyncDisposable; dispose the container asynchronously.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void ManaCostRendersOneDiscPerSymbol()
    {
        var cut = Render<ManaCostView>(p => p.Add(x => x.Cost, "{2}{W}{U/B}{X}"));
        var discs = cut.FindAll(".ms");
        Assert.Equal(4, discs.Count);
        Assert.Contains("ms-n", discs[0].ClassName);
        Assert.Contains("ms-w", discs[1].ClassName);
        Assert.Contains("ms-hybrid", discs[2].ClassName);
        Assert.Contains("ms-x", discs[3].ClassName);
        Assert.Equal("2", discs[0].TextContent);
    }

    [Fact]
    public void ManaCostIgnoresTheSecondFaceOfSplitCosts()
    {
        var cut = Render<ManaCostView>(p => p.Add(x => x.Cost, "{1}{R} // {1}{U}"));
        Assert.Equal(2, cut.FindAll(".ms").Count);
    }

    [Fact]
    public void ColorPipsFollowWubrgOrder()
    {
        var cut = Render<ColorPips>(p => p.Add(x => x.Value, Color.G | Color.W));
        var pips = cut.FindAll(".pip");
        Assert.Equal(2, pips.Count);
        Assert.Contains("pip-w", pips[0].ClassName);
        Assert.Contains("pip-g", pips[1].ClassName);
        var colorless = Render<ColorPips>(p => p.Add(x => x.Value, Color.None));
        Assert.Single(colorless.FindAll(".pip-c"));
    }

    [Fact]
    public void StartupGateShowsProgressAndErrors()
    {
        var state = Services.GetRequiredService<AppState>();
        var cut = Render<StartupGate>();
        Assert.Contains("Connecting", cut.Markup);
        Assert.DoesNotContain("Retry", cut.Markup);

        state.StartupError = "unreachable";
        state.Notify();
        cut.WaitForAssertion(() => Assert.Contains("Retry", cut.Markup));
        Assert.Contains("could not be reached", cut.Markup);

        state.StartupError = "index";
        state.Notify();
        cut.WaitForAssertion(() => Assert.Contains("no card index", cut.Markup));
    }

    [Fact]
    public void MatchReportShowsCountsAndUnmatchedRows()
    {
        var report = new MatchReport { TotalRows = 3, MatchedRows = 2, MatchedCards = 2, MatchedCopies = 7 };
        report.Unmatched.Add(new UnmatchedRow(4, "Lightnig Bolt", 1, "Lightning Bolt", 1));
        report.Excluded.Add(new ExcludedRow(5, "Goblin", 2, "token"));
        var parsed = new ParsedCollection { ProviderId = "archidekt", ProviderName = "Archidekt", Rows = [] };
        var cut = Render<MatchReportView>(p => p.Add(x => x.Report, report).Add(x => x.Parsed, parsed));
        Assert.Contains("Archidekt", cut.Markup);
        Assert.Contains("Matched: 2", cut.Markup);
        Assert.Contains("Unmatched: 1", cut.Markup);
        Assert.Contains("Excluded: 1", cut.Markup);
    }

    [Fact]
    public void MatchReportExplainsArenaImports()
    {
        var report = new MatchReport { TotalRows = 2, MatchedRows = 1, MatchedCards = 1, MatchedCopies = 4 };
        report.Unmatched.Add(new UnmatchedRow(2, "Arena #99999", 1, null, 0));
        var parsed = new ParsedCollection
        {
            ProviderId = "arena",
            ProviderName = "MTG Arena log",
            Rows = [],
            Arena = new DeckBuilder.Core.Arena.ArenaImportInfo(false, 0, 3, 1, ["Merfolk Teeny"]),
        };
        var cut = Render<MatchReportView>(p => p.Add(x => x.Report, report).Add(x => x.Parsed, parsed));
        Assert.Contains("decks: 3, card pools: 1", cut.Markup);
        Assert.Contains("Merfolk Teeny", cut.Markup);
        Assert.Contains("Nothing to fix on your side", cut.Markup);
    }

    [Fact]
    public void PolishStringsSwitchWithoutReload()
    {
        var state = Services.GetRequiredService<AppState>();
        var cut = Render<StartupGate>();
        Assert.Contains("Connecting", cut.Markup);
        state.Language = Language.Pl;
        state.Notify();
        cut.WaitForAssertion(() => Assert.Contains("Łączenie", cut.Markup));
    }
}
