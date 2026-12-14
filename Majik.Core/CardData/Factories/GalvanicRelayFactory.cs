using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Galvanic Relay (Strixhaven: Mystical Archive,
/// {2}{R}).
///
/// Sorcery. Oracle text:
///   "Exile the top card of your library. During your next turn, you may play
///    that card.
///    Storm (When you cast this spell, copy it for each spell cast before
///    it this turn.)"
///
/// ## Implemented
/// - <b>Sorcery {2}{R}</b> (Red) card shape, owner / controller wired.
/// - <b>Storm trigger (CR 702.40a)</b> — built via
///   <see cref="StormHelper.Build"/>. Fires on this spell's
///   <see cref="SpellCastEvent"/> with <c>activeZones = Stack</c> and
///   copies the spell for each other spell the controller has cast this
///   turn. CR 702.40a counts every player's; the shared helper counts only
///   the controller's (#3593).
///
/// ## Not implemented
/// The first sentence. <see cref="BuildDefinition"/> exiles the top X cards,
/// X given by its caller, which is not the printed text and which no game
/// runs: the card is refused (<see cref="UnsupportedSpells"/>, #4408).
///
/// ## Entry points
/// - <see cref="Create(CardBuildContext)"/> — the card as a game builds it: the
///   Storm trigger counts the game's spells this turn and copies on its stack.
/// - <see cref="Create(Player)"/> — the card shape, with no game.
/// </summary>
[CardName("Galvanic Relay")]
public static class GalvanicRelayFactory
{
    public const string CardName = "Galvanic Relay";
    public const string PrintedManaCost = "{2}{R}";

    /// <summary>Galvanic Relay as a game builds it. CR 702.40a — the Storm
    /// trigger reads the spells cast this turn from the game's turn history; the
    /// card's zone binds it while it is a spell (CR 603.6).</summary>
    public static Sorcery Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Build(ctx.Owner, ctx.Services.Stack, ctx.Services.TurnState);
    }

    /// <summary>The card shape and its Storm trigger, with no game.</summary>
    public static Sorcery Create(Player owner) => Build(owner, stack: null, turnState: null);

    private static Sorcery Build(Player owner, Majik.Core.Stack.Stack? stack, TurnState? turnState)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Sorcery(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(StormHelper.Build(card, owner, stack, turnState));
        return card;
    }

    /// <summary>
    /// Build the resolve-time <see cref="SpellDefinition"/> for Galvanic
    /// Relay: exile the top <paramref name="getXFn"/>() cards of
    /// <paramref name="controller"/>'s library. Stops short silently if
    /// the library runs out (CR 117.x — illegal action portions ignored).
    /// </summary>
    /// <param name="controller">The resolving controller — only their
    /// library is exiled from. CR 700.6 — the controller of a copy is
    /// the controller of the original.</param>
    /// <param name="getXFn">The number of cards to exile, read as the effect
    /// runs.</param>
    public static SpellDefinition BuildDefinition(
        Player controller, Func<int> getXFn)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(getXFn);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: Array.Empty<TargetRequest>(),
            EffectFactory: _ => new IEffect[]
            {
                new Effect(
                    $"{CardName}: exile the top X cards of your library (X = times cast this turn)",
                    () =>
                    {
                        var x = Math.Max(0, getXFn());
                        for (var i = 0; i < x; i++)
                        {
                            var top = controller.Zones.Library.GetCards().FirstOrDefault();
                            if (top is null) return;
                            controller.Zones.Library.RemoveCard(top);
                            controller.Zones.Exile.AddCard(top);
                            top.SetZone(ZoneType.Exile);
                        }
                    }),
            });
    }
}
