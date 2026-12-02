using LeagueOverlay.Core.Analysis;
using LeagueOverlay.Core.Builds;
using LeagueOverlay.Core.Data;

namespace LeagueOverlay.Core.History;

/// <summary>A tendency seen across your saved games, compared with your lane opponents.</summary>
public enum PlayTrait
{
    /// <summary>Dies clearly more than the lane opponent: sturdier minor runes.</summary>
    Fragile,
    /// <summary>Gets clearly more kills (or solo kills): runes that reward early fights.</summary>
    Aggressive,
    /// <summary>Out-farms the opponent without fighting more: scaling runes.</summary>
    Farmer,
    /// <summary>In more of the team's kills, or more vision: movement and map runes.</summary>
    Roamer,
}

/// <param name="Strength">How far past the threshold (1 = just at it).</param>
/// <param name="Evidence">"you die 2.1 more times a game than your lane opponent".</param>
public sealed record TraitScore(PlayTrait Trait, double Strength, string Evidence);

/// <summary>One minor rune swapped to fit your play style.</summary>
public sealed record RuneChange(int From, int To, PlayTrait Trait, string Why);

/// <summary>
/// Your play style from your saved games: each game you're compared with the player in your position on the other
/// team (deaths, kills, solo kills, CS, kill participation, vision), scaled to a 30-minute game and averaged.
/// Only clear tendencies count. <see cref="Adapt"/> then swaps a few minor runes of a page (same tree and row, so the
/// keystone and the trees high-ranked players chose stay) towards runes that suit them.
/// </summary>
public sealed record PlayStyle(int Games, string? Position, ValueList<TraitScore> Traits)
{
    /// <summary>Fewer games with a lane opponent than this and nothing is said about your play style.</summary>
    public const int MinGames = 5;
    /// <summary>The newest games used (play style changes; old games say less).</summary>
    public const int MaxGames = 40;
    /// <summary>At most this many minor runes are changed, so the page stays close to the proven one.</summary>
    public const int MaxChanges = 3;

    // Thresholds per 30 minutes of game, against the lane opponent.
    public const double DeathsGap = 1.5, KillsGap = 1.5, SoloKills = 1.0, CsGap = 18, KpGap = 0.10, VisionGap = 9;

    public static readonly PlayStyle None = new(0, null, ValueList<TraitScore>.Empty);
    public bool IsEmpty => Traits.Count == 0;

    /// <summary>Minor runes that suit each trait, best first. Names not in the current rune data are skipped.</summary>
    public static readonly IReadOnlyDictionary<PlayTrait, string[]> Runes = new Dictionary<PlayTrait, string[]>
    {
        [PlayTrait.Fragile] = ["Second Wind", "Bone Plating", "Conditioning", "Triumph", "Taste of Blood", "Overgrowth", "Biscuit Delivery", "Nullifying Orb"],
        [PlayTrait.Aggressive] = ["Sudden Impact", "Cheap Shot", "Grisly Mementos", "Coup de Grace", "Scorch", "Presence of Mind", "Cut Down"],
        [PlayTrait.Farmer] = ["Legend: Bloodline", "Legend: Alacrity", "Gathering Storm", "Absolute Focus", "Cosmic Insight", "Overgrowth", "Ultimate Hunter", "Transcendence"],
        [PlayTrait.Roamer] = ["Celerity", "Relentless Hunter", "Deep Ward", "Sixth Sense", "Magical Footwear", "Approach Velocity", "Waterwalking", "Nimbus Cloak"],
    };

    private sealed record Sample(double Deaths, double Kills, double Solo, bool HasSolo, double Cs, double Kp, double Vision);

    /// <param name="games">Saved games, newest first.</param>
    /// <param name="position">Your role now: games in it are used when there are enough, else all roles.</param>
    public static PlayStyle From(IEnumerable<GameRecord> games, string? position = null)
    {
        var all = games.Select(g => (Game: g, Sample: SampleOf(g))).Where(x => x.Sample is not null).Take(MaxGames * 3).ToList();
        var inRole = position is null ? [] : all.Where(x => string.Equals(x.Game.Position, position, StringComparison.OrdinalIgnoreCase)).ToList();
        bool useRole = inRole.Count >= MinGames;
        var samples = (useRole ? inRole : all).Take(MaxGames).Select(x => x.Sample!).ToList();
        if (samples.Count < MinGames) return None with { Games = samples.Count };

        double deaths = samples.Average(s => s.Deaths), kills = samples.Average(s => s.Kills), cs = samples.Average(s => s.Cs);
        double kp = samples.Average(s => s.Kp), vision = samples.Average(s => s.Vision);
        var withSolo = samples.Where(s => s.HasSolo).ToList();
        double solo = withSolo.Count >= MinGames ? withSolo.Average(s => s.Solo) : 0;

        var traits = new List<TraitScore>();
        if (deaths >= DeathsGap)
            traits.Add(new(PlayTrait.Fragile, deaths / DeathsGap, $"you die {deaths:0.#} more times a game than your lane opponent"));
        if (kills >= KillsGap || solo >= SoloKills)
            traits.Add(new(PlayTrait.Aggressive, Math.Max(kills / KillsGap, solo / SoloKills),
                kills >= KillsGap ? $"you get {kills:0.#} more kills a game than your lane opponent" : $"you get {solo:0.#} solo kills a game"));
        if (cs >= CsGap && kills < KillsGap)
            traits.Add(new(PlayTrait.Farmer, cs / CsGap, $"you farm {cs:0} more CS a game than your lane opponent"));
        if (kp >= KpGap || vision >= VisionGap)
            traits.Add(new(PlayTrait.Roamer, Math.Max(kp / KpGap, vision / VisionGap),
                kp >= KpGap ? $"you're in {kp:P0} more of your team's kills than your lane opponent" : $"you have {vision:0} more vision score a game than your lane opponent"));
        return new PlayStyle(samples.Count, useRole ? position : null, new ValueList<TraitScore>(traits.OrderByDescending(t => t.Strength)));
    }

    /// <summary>You minus your lane opponent in one game, scaled to 30 minutes. Null without an opponent (ARAM, missing role).</summary>
    private static Sample? SampleOf(GameRecord g)
    {
        double minutes = g.Duration / 60;
        if (minutes < 10 || g.Me is not { } me) return null;
        double scale = 30 / minutes;
        // Riot's match history when the game has it (more numbers, roles always set), else what was recorded live.
        if (g.PostGame is { } post && post.Find(me.Key) is { } mine && post.Opponent(mine) is { } opp)
            return new Sample((mine.Deaths - opp.Deaths) * scale, (mine.Kills - opp.Kills) * scale, mine.SoloKills * scale, true,
                (mine.Cs - opp.Cs) * scale, mine.KillParticipation - opp.KillParticipation, (mine.VisionScore - opp.VisionScore) * scale);
        if (string.IsNullOrEmpty(me.Position)) return null;
        var rival = g.Players.FirstOrDefault(p => !p.MyTeam && string.Equals(p.Position, me.Position, StringComparison.OrdinalIgnoreCase));
        if (rival is null) return null;
        double Kp(RecordedPlayer p) => (p.Kills + p.Assists) / (double)Math.Max(1, g.Players.Where(o => o.MyTeam == p.MyTeam).Sum(o => o.Kills));
        return new Sample((me.Deaths - rival.Deaths) * scale, (me.Kills - rival.Kills) * scale, 0, false,
            (me.CreepScore - rival.CreepScore) * scale, Kp(me) - Kp(rival), (me.VisionScore - rival.VisionScore) * scale);
    }

    /// <summary>
    /// The page with up to <see cref="MaxChanges"/> minor runes swapped for ones that suit your traits, strongest trait
    /// first. Only within the same tree and row, so the page stays valid and keeps its keystone, trees and shards.
    /// A rune already on the page that suits any of your traits is kept.
    /// </summary>
    public (RuneSetup Page, ValueList<RuneChange> Changes) Adapt(RuneSetup page, RuneCatalog runes)
    {
        if (IsEmpty || !page.IsComplete || !runes.IsLoaded) return (page, ValueList<RuneChange>.Empty);
        var perks = page.Perks.ToArray();
        var liked = Traits.SelectMany(t => Runes[t.Trait]).Select(runes.ByName).OfType<RuneInfo>().Select(r => r.Id).ToHashSet();
        // Slots 1-3: primary tree rows 1-3; slots 4-5: the two secondary runes.
        var locked = Enumerable.Range(1, 5).Where(i => liked.Contains(perks[i])).ToHashSet();
        var changes = new List<RuneChange>();

        foreach (var trait in Traits)
        {
            foreach (var name in Runes[trait.Trait])
            {
                if (changes.Count >= MaxChanges) break;
                if (runes.ByName(name) is not { Row: > 0 } rune) continue;
                int slot = rune.Style == page.Primary ? rune.Row
                    : rune.Style == page.Secondary ? Enumerable.Range(4, 2).FirstOrDefault(i => runes.Get(perks[i])?.Row == rune.Row)
                    : 0;
                if (slot is < 1 or > 5 || locked.Contains(slot) || perks[slot] == rune.Id) continue;
                if (rune.Style == page.Primary && runes.Get(perks[slot]) is { } current && current.Row != rune.Row) continue; // unexpected page layout
                changes.Add(new RuneChange(perks[slot], rune.Id, trait.Trait, trait.Evidence));
                perks[slot] = rune.Id;
                locked.Add(slot);
            }
        }
        return changes.Count == 0 ? (page, ValueList<RuneChange>.Empty)
            : (page with { Perks = new ValueList<int>(perks) }, new ValueList<RuneChange>(changes));
    }

    /// <summary>"Bone Plating instead of Demolish: you die 2.1 more times a game than your lane opponent".</summary>
    public static string Describe(RuneChange c, RuneCatalog runes) => $"{runes.Name(c.To)} instead of {runes.Name(c.From)}: {c.Why}";
}
