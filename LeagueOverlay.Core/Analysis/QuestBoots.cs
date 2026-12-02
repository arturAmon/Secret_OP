using LeagueOverlay.Core.Data;
using LeagueOverlay.Core.Live;

namespace LeagueOverlay.Core.Analysis;

/// <summary>What boots you have, as far as can be told (see <see cref="QuestBootsTracker"/>).</summary>
public enum BootsState { None, Basic, Upgraded }

/// <summary>
/// The bot lane role quest moves your boots into an extra slot, and the live game API doesn't report that slot: once
/// the boots are there they vanish from the inventory it gives, and boots bought after the quest go straight there and
/// never show up. So for a bot laner this remembers, per game:
/// boots seen in the inventory (they're still yours after moving), and purchases that went nowhere visible: your gold
/// dropped by a boots price while nothing new showed up in the inventory (only boots can go into that slot).
/// </summary>
public sealed class QuestBootsTracker
{
    /// <summary>Gold spent with nothing new in the inventory that counts as buying Boots (300g, less income between reads).</summary>
    public const int MinHiddenSpend = 220;
    /// <summary>Hidden spending at least this big is a tier-2 pair (or an upgrade of hidden Boots), not just Boots.</summary>
    public const int UpgradeSpend = 450;

    private string? _gameKey;
    private double _lastTime;
    private double? _lastGold;
    private int _lastValue;
    private BootsState _state;

    public BootsState State => _state;

    /// <summary>One read of the game. Returns the boots you have, including any in the hidden quest slot.</summary>
    public BootsState Update(LiveGame game, ItemCatalog items)
    {
        if (game.Me is not { } me || game.ActivePlayer is not { } active || game.GameData is not { } gd) return BootsState.None;
        string gameKey = me.ChampionKey;
        if (gameKey != _gameKey || gd.GameTime < _lastTime - 5)
        {
            _gameKey = gameKey;
            _lastGold = null;
            _state = BootsState.None;
        }
        _lastTime = gd.GameTime;

        // Boots you can see: the tracker only ever goes up (boots moved into the quest slot are still yours).
        var visible = me.Items.Any(items.IsUpgradedBoots) ? BootsState.Upgraded
            : me.Items.Any(i => items.Get(i.ItemID) is { IsBoots: true }) ? BootsState.Basic : BootsState.None;
        if (visible > _state) _state = visible;

        int value = me.Items.Sum(items.ValueOf);
        if (ItemSlotsHaveQuest(me) && _lastGold is { } before)
        {
            // Gold that left without anything new in the inventory to show for it (selling and income make this negative).
            // Gold must really have gone down: items changing into others by themselves (Manamune into Muramana) move
            // the inventory value without spending anything.
            double spent = before - active.CurrentGold;
            double hidden = spent < 100 ? 0 : spent - (value - _lastValue);
            if (hidden >= UpgradeSpend || (hidden >= MinHiddenSpend && _state == BootsState.Basic)) _state = BootsState.Upgraded;
            else if (hidden >= MinHiddenSpend && _state == BootsState.None) _state = BootsState.Basic;
        }
        _lastGold = active.CurrentGold;
        _lastValue = value;
        return _state;
    }

    /// <summary>Only the bot lane has the boots quest.</summary>
    private static bool ItemSlotsHaveQuest(Player me) => string.Equals(me.Position, "BOTTOM", StringComparison.OrdinalIgnoreCase);
}
