using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Spirit of the Labyrinth ({1}{W}), enchantment creature — Spirit, 3/1.
/// The shared draw limit applies to every player (CR 121.2b).
/// </summary>
[CardName("Spirit of the Labyrinth")]
public static class SpiritOfTheLabyrinthFactory
{
    public const string CardName = "Spirit of the Labyrinth";
    public const string Slug = "spirit-of-the-labyrinth";
    public const int Power = 3;
    public const int Toughness = 1;

    /// <summary>
    /// Construct Spirit of the Labyrinth with no live wiring. Shape /
    /// dispatcher posture — the printed static silently no-ops (no player
    /// resolver / bus). This is the overload <see cref="NamedCardFactory"/>
    /// dispatches to.
    /// </summary>
    public static Creature Create(Player owner)
        => Create(owner, playerResolver: null, eventBus: null);

    /// <summary>
    /// Construct Spirit of the Labyrinth with the printed-static lifecycle
    /// wired against <paramref name="eventBus"/> and per-player
    /// <see cref="ReplacementBus"/> registration via
    /// <paramref name="playerResolver"/>.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="playerResolver">Returns the set of players the
    /// restriction applies to. Per the printed "each player" this should be
    /// ALL players in the game (including Spirit's controller). Each player
    /// must have a non-null <see cref="Player.Replacements"/> bus for the
    /// restriction to take effect; players without a bus are silently
    /// skipped. Called when Spirit enters the battlefield. May be null —
    /// restriction simply won't activate.</param>
    /// <param name="eventBus">Event bus for battlefield entry and exit tracking.
    /// May be null to check only the initial zone.</param>
    public static Creature Create(
        Player owner,
        Func<IReadOnlyList<Player>>? playerResolver,
        IEventBus? eventBus)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name,
        // Creature+Enchantment, Spirit subtype, {1}{W}, 3/1). The JSON
        // carries no abilities — the printed static is layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        // -- Printed static (CR 117.1a) — "Each player can't draw more than
        //    one card each turn." ----------------------------------------
        if (playerResolver is not null)
            DrawLimitReplacement.Attach(card, playerResolver, eventBus, maximum: 1, opponentsOnly: false);

        return card;
    }
}
