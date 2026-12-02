using LeagueOverlay.Core.Analysis;
using LeagueOverlay.Core.Builds;
using LeagueOverlay.Core.Live;
using static LeagueOverlay.Tests.Fixtures;

namespace LeagueOverlay.Tests;

public class ItemRuleTests
{
    [Fact]
    public void Penetration_items_of_the_same_kind_are_never_combined()
    {
        var items = Data.Items;
        Assert.True(items.Get(3036)!.UniqueGroups.Overlaps(items.Get(3033)!.UniqueGroups)); // Lord Dominik's + Mortal Reminder
        Assert.True(items.Get(3135)!.UniqueGroups.Overlaps(items.Get(3137)!.UniqueGroups)); // Void Staff + Cryptbloom
        Assert.False(items.Get(3036)!.UniqueGroups.Overlaps(items.Get(3135)!.UniqueGroups)); // armor and magic pen together are fine
        Assert.False(items.Get(3031)!.UniqueGroups.Overlaps(items.Get(3036)!.UniqueGroups)); // Infinity Edge has none

        // Owning Lord Dominik's: Mortal Reminder (also % armor pen) is never suggested.
        var me = P("Jinx", "ORDER", "BOTTOM", 14, 3036, 3031, 3006);
        var advice = ItemRecommender.Recommend(Game(me, 5000, P("Soraka", "CHAOS", "UTILITY", 14), P("Aatrox", "CHAOS", "TOP", 14)), Data);
        var suggested = advice.Situational.Select(s => s.ItemId).Append(advice.Core?.ItemId ?? 0);
        Assert.DoesNotContain(3033, suggested);
    }

    [Fact]
    public void Carrying_the_eye_of_the_herald_is_not_a_missing_trinket()
    {
        // A support who already swapped to Oracle Lens picks up the herald: the eye takes the trinket slot.
        var me = P("Leona", "ORDER", "UTILITY", 9, 3866, 3513);
        var game = Game(me, 0, P("Zed", "CHAOS", "MIDDLE", 9));
        game.GameData!.GameTime = 900;
        Assert.Null(ItemRecommender.Recommend(game, Data).Reminder);
        Assert.True(ItemRecommender.HoldsObjectiveItem(me, Data.Items));
        Assert.False(ItemRecommender.HoldsObjectiveItem(P("Leona", "ORDER", "UTILITY", 9, 3866, 3364), Data.Items));
        // Unknown to Data Dragon: recognised by name.
        Assert.True(ItemRecommender.HoldsObjectiveItem(new Player { Items = [new PlayerItem { ItemID = 99999, DisplayName = "Eye of the Herald" }] }, Data.Items));
    }

    private static LiveGame Read(QuestBootsTracker tracker, double time, double gold, params int[] items)
    {
        var game = Game(P("Jinx", "ORDER", "BOTTOM", 10, items), gold, P("Zed", "CHAOS", "MIDDLE", 10));
        game.GameData!.GameTime = time;
        tracker.Update(game, Data.Items);
        return game;
    }

    [Fact]
    public void Boots_moved_into_the_quest_slot_are_remembered()
    {
        var tracker = new QuestBootsTracker();
        Read(tracker, 600, 500, 3031, 3006);   // Berserker's in the inventory
        var game = Read(tracker, 610, 520, 3031); // quest done: they vanish from what the live API reports
        Assert.Equal(BootsState.Upgraded, tracker.State);
        var advice = ItemRecommender.Recommend(game, Data, boots: tracker.State);
        Assert.DoesNotContain(advice.Situational, s => Data.Items.Get(s.ItemId)?.IsBoots == true);
    }

    [Fact]
    public void Boots_bought_after_the_quest_are_seen_from_the_gold_spent()
    {
        var tracker = new QuestBootsTracker();
        Read(tracker, 900, 1400, 3031);
        Read(tracker, 901, 1102, 3031);   // 300g gone, nothing new in the inventory: Boots in the quest slot
        Assert.Equal(BootsState.Basic, tracker.State);
        Read(tracker, 1200, 1300, 3031);
        Read(tracker, 1201, 500, 3031);   // 800g more into the slot: upgraded
        Assert.Equal(BootsState.Upgraded, tracker.State);
    }

    [Fact]
    public void Buying_or_selling_visible_items_is_not_mistaken_for_quest_boots()
    {
        var tracker = new QuestBootsTracker();
        Read(tracker, 900, 1400, 3031);
        Read(tracker, 901, 1050, 3031, 1036);  // bought a Long Sword: in the inventory
        Read(tracker, 902, 1300, 3031);        // sold it
        Read(tracker, 960, 1500, 3031);        // income
        Assert.Equal(BootsState.None, tracker.State);

        // Not a bot laner: there's no quest slot.
        var mid = new QuestBootsTracker();
        LiveGame G(double t, double gold) { var g = Game(P("Ahri", "ORDER", "MIDDLE", 10, 3089), gold); g.GameData!.GameTime = t; mid.Update(g, Data.Items); return g; }
        G(900, 1400); G(901, 1100);
        Assert.Equal(BootsState.None, mid.State);

        // A new game starts from scratch.
        Read(tracker, 600, 500, 3006);
        Read(tracker, 30, 500);
        Assert.Equal(BootsState.None, tracker.State);
    }

    private static BuildRecord B(int[] items, int boots, bool win = true) => new(81, "BOTTOM", win, items, boots);

    [Fact]
    public void A_champion_built_two_ways_shows_both_and_never_mixes_them()
    {
        var root = Path.Combine(Path.GetTempPath(), "lo_styles_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = BuildStore.Load(root, "EUW1", "16.23");
            // Ezreal: 20 AD games, 14 AP games.
            for (int i = 0; i < 20; i++) store.Add($"ad{i}", [B([3031, 3036, 3071], 3006, win: i % 2 == 0)]);
            for (int i = 0; i < 14; i++) store.Add($"ap{i}", [B([3089, 3135, 3157], 3020)]);
            var library = new BuildLibrary(store, null, Data.Items);

            var build = library.For(81, "BOTTOM")!;
            Assert.Equal("AD", build.Style);
            Assert.True(build.IsVariant);
            Assert.Equal(20, build.Games);
            Assert.Equal([3031, 3036, 3071], build.Path);                // no AP item mixed in
            var ap = Assert.Single(build.Alternatives);
            Assert.Equal("AP", ap.Style);
            Assert.Equal(14 / 34.0, ap.StyleShare, 3);
            Assert.Equal([3089, 3135, 3157], ap.Path);
            Assert.Equal(1.0, ap.WinRate);
            Assert.Equal(3020, ap.BootsShare.MaxBy(b => b.Value).Key);

            // In game: started AP, so the AP build is followed.
            Assert.Same(ap, build.Matching([3089]));
            Assert.Same(build, build.Matching([3031]));
            Assert.Same(build, build.Matching([]));

            // Without item stats there's one build, as before.
            var plain = new BuildLibrary(store, null).For(81, "BOTTOM")!;
            Assert.Empty(plain.Alternatives);
            Assert.False(plain.IsVariant);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void A_rare_second_style_is_not_shown()
    {
        var root = Path.Combine(Path.GetTempPath(), "lo_styles_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = BuildStore.Load(root, "EUW1", "16.23");
            for (int i = 0; i < 40; i++) store.Add($"ad{i}", [B([3031, 3036, 3071], 3006)]);
            for (int i = 0; i < 6; i++) store.Add($"ap{i}", [B([3089, 3135, 3157], 3020)]); // 13%: an off-meta few
            var build = new BuildLibrary(store, null, Data.Items).For(81, "BOTTOM")!;
            Assert.Empty(build.Alternatives);
            Assert.False(build.IsVariant);
            Assert.Equal("AD", build.Style);
            Assert.Equal(46, build.Games);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
