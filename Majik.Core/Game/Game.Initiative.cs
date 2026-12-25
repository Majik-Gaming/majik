using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Game;

public sealed partial class Game
{
    private PlayerDesignation? _initiative;

    /// <summary>CR 727.1, 727.3. The one player who has the initiative, if any.</summary>
    public Player? Initiative => _initiative?.Holder;

    private PlayerDesignation InitiativeDesignation => _initiative ??= new(this, new(
        InherentTriggers: holder =>
        [
            InitiativeTriggers.Takeover(holder),
            InitiativeTriggers.Upkeep(holder),
            InitiativeTriggers.Taken(holder),
        ],
        CanHold: player => !player.HasLost,
        AnnounceChange: (previous, next) =>
        {
            // CR 727.4 — a successor "takes the initiative". With nobody to
            // take it, nobody does.
            if (next is not null) Services.EventBus.Publish(new InitiativeTakenEvent(previous, next));
        },
        AnnounceRetake: player => Services.EventBus.Publish(new InitiativeTakenEvent(player, player))));

    /// <summary>
    /// CR 727.3, 727.5. Returns true if this player takes the initiative, which
    /// its holder may do again. Called on the game flow.
    /// </summary>
    public bool TakeInitiative(Player player) => InitiativeDesignation.Give(player);

    private void RestoreInitiative(Game source, ClonedGame copy)
    {
        if (source._initiative is { } designation) InitiativeDesignation.RestoreFrom(designation, copy);
    }
}
