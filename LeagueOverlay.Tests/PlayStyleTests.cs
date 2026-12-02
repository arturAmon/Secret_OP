using LeagueOverlay.Core.Analysis;
using LeagueOverlay.Core.Builds;
using LeagueOverlay.Core.Data;
using LeagueOverlay.Core.History;

namespace LeagueOverlay.Tests;

public class PlayStyleTests
{
    private static RuneCatalog Runes => RuneTests.Runes;

    /// <summary>A recorded 30-minute game: you against the enemy in the same position.</summary>
    private static GameRecord Game(int kills, int deaths, int cs, int oppKills = 3, int oppDeaths = 3, int oppCs = 200, string position = "TOP",
        double vision = 20, double oppVision = 20)
    {
        var me = new RecordedPlayer("Me#EUW", "Me", "Garen", position, true, true, 14, kills, deaths, 4, cs, 10000, [], vision);
        var ally = new RecordedPlayer("Ally#EUW", "Ally", "Ahri", "MIDDLE", true, false, 14, 6, 3, 5, 220, 10000, [], 20);
        var opp = new RecordedPlayer("Opp#EUW", "Opp", "Darius", position, false, false, 14, oppKills, oppDeaths, 4, oppCs, 10000, [], oppVision);
        var enemyMid = new RecordedPlayer("Mid#EUW", "Mid", "Zed", "MIDDLE", false, false, 14, 6, 3, 5, 220, 10000, [], 20);
        return new GameRecord(new DateTime(2026, 11, 1), "CLASSIC", "Win", 30 * 60, "Garen", "Garen", position, 0, 0, [],
            [me, ally, opp, enemyMid], [], [], 0, new HistorySnapshot([], [], [], [], 0));
    }

    private static RuneSetup Page(string keystone, string[] primary, string[] secondary)
    {
        var k = Runes.ByName(keystone)!;
        var minors = primary.Concat(secondary).Select(n => Runes.ByName(n)!).ToList();
        int sub = minors[^1].Style;
        return new RuneSetup(k.Style, sub, new ValueList<int>(new[] { k.Id }.Concat(minors.Select(m => m.Id)).Concat([5008, 5008, 5011])));
    }

    [Fact]
    public void Too_few_games_says_nothing()
    {
        var style = PlayStyle.From(Enumerable.Repeat(Game(1, 9, 150), PlayStyle.MinGames - 1));
        Assert.True(style.IsEmpty);
    }

    [Fact]
    public void Dying_more_than_the_lane_opponent_is_fragile_and_out_farming_without_fighting_is_a_farmer()
    {
        var fragile = PlayStyle.From(Enumerable.Repeat(Game(kills: 3, deaths: 7, cs: 200), 8));
        Assert.Equal(PlayTrait.Fragile, Assert.Single(fragile.Traits).Trait);
        Assert.Contains("die 4 more times", fragile.Traits[0].Evidence);

        var farmer = PlayStyle.From(Enumerable.Repeat(Game(kills: 3, deaths: 3, cs: 260), 8));
        Assert.Equal(PlayTrait.Farmer, Assert.Single(farmer.Traits).Trait);

        var even = PlayStyle.From(Enumerable.Repeat(Game(kills: 3, deaths: 3, cs: 205), 8));
        Assert.True(even.IsEmpty);
    }

    [Fact]
    public void Games_in_the_current_role_are_preferred_when_there_are_enough()
    {
        var games = Enumerable.Repeat(Game(3, 8, 200, position: "MIDDLE"), 6).Concat(Enumerable.Repeat(Game(3, 3, 200, position: "TOP"), 10)).ToList();
        Assert.Equal(PlayTrait.Fragile, PlayStyle.From(games, "MIDDLE").Traits.Single().Trait);
        Assert.True(PlayStyle.From(games, "TOP").IsEmpty);
        Assert.Equal("TOP", PlayStyle.From(games, "TOP").Position);
        Assert.Null(PlayStyle.From(games, "JUNGLE").Position); // too few jungle games: every role
    }

    [Fact]
    public void Adapting_swaps_minor_runes_in_the_same_rows_and_keeps_keystone_trees_and_shards()
    {
        // Conqueror + Resolve: a fragile player gets sturdier runes where the page has room for them.
        var page = Page("Conqueror", ["Presence of Mind", "Legend: Alacrity", "Coup de Grace"], ["Demolish", "Overgrowth"]);
        Assert.True(page.IsComplete);
        var fragile = PlayStyle.From(Enumerable.Repeat(Game(kills: 3, deaths: 7, cs: 200), 8));
        var (adapted, changes) = fragile.Adapt(page, Runes);

        Assert.Equal(page.Keystone, adapted.Keystone);
        Assert.Equal(page.Primary, adapted.Primary);
        Assert.Equal(page.Secondary, adapted.Secondary);
        Assert.Equal(page.Perks.Skip(6), adapted.Perks.Skip(6));
        Assert.InRange(changes.Count, 1, PlayStyle.MaxChanges);
        Assert.Contains(changes, c => Runes.Name(c.To) == "Triumph" && Runes.Name(c.From) == "Presence of Mind");
        Assert.Contains(Runes.ByName("Overgrowth")!.Id, adapted.Perks); // already suits the player: kept
        foreach (var c in changes)
        {
            Assert.Equal(Runes.Get(c.From)!.Row, Runes.Get(c.To)!.Row);
            Assert.Equal(Runes.Get(c.From)!.Style, Runes.Get(c.To)!.Style);
            Assert.Contains("lane opponent", PlayStyle.Describe(c, Runes));
        }
    }

    [Fact]
    public void No_traits_leave_the_page_alone()
    {
        var page = Page("Conqueror", ["Presence of Mind", "Legend: Alacrity", "Coup de Grace"], ["Demolish", "Overgrowth"]);
        var (same, changes) = PlayStyle.None.Adapt(page, Runes);
        Assert.Same(page, same);
        Assert.Empty(changes);
    }
}
