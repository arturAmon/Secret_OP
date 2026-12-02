using LeagueOverlay.Core.Builds;
using LeagueOverlay.Core.Data;
using LeagueOverlay.Core.Live;

namespace LeagueOverlay.Core.Analysis;

/// <summary>Everything the overlay draws. Value-equal, so the UI can skip redraws when nothing changed.</summary>
/// <param name="Stacks">Counters such as Dark Seal Glory or Veigar's stacks (see <see cref="StackTracker"/>).</param>
public sealed record OverlayState(GoldSummary Gold, LaneSummary? Lanes, Lane? MyLane, ItemAdvice Items, ValueList<StackInfo>? Stacks = null)
{
    /// <param name="popularBuilds">Looks up popular builds by numeric champion key and position; null = rules only.</param>
    public static OverlayState Build(LiveGame game, StaticData data, int levelWeight = LaneAnalyzer.DefaultLevelWeight,
        Func<int, string?, ChampionBuild?>? popularBuilds = null, StackTracker? stacks = null, SurprisePlan? surprise = null,
        QuestBootsTracker? questBoots = null)
    {
        var gold = GoldAnalyzer.Analyze(game, data.Items);
        var lanes = LaneAnalyzer.Analyze(game, data.Items, levelWeight);
        var myLane = game.Me is { } me ? LaneAnalyzer.LaneOf(me) : null;
        int? myLaneScore = myLane is { } l ? lanes?.Get(l)?.Score : null;
        var popular = game.Me is { } m && popularBuilds is not null && data.Champion(m.ChampionKey) is { Key: > 0 } champ
            ? popularBuilds(champ.Key, m.BuildPosition)?.Matching(m.Items.Select(i => i.ItemID)) // the way you're building it
            : null;
        var report = stacks?.Update(game, data) ?? StackReport.None;
        BootsState? boots = questBoots?.Update(game, data.Items);
        var items = ItemRecommender.Recommend(game, data, myLaneScore, popular, report.DarkSealFull, surprise, boots);
        return new OverlayState(gold, lanes, myLane, items, report.Lines);
    }
}
