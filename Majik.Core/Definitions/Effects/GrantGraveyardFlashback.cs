using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Grant flashback at the mana cost to the controller's current instant and sorcery cards
    /// in their graveyard until cleanup (CR 611.2c, 702.34a, 514.2).</summary>
    public sealed record GrantGraveyardFlashback : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.GrantGraveyardFlashback()";

        internal override Func<SpellEmptinessProbe, bool> WouldChangeSpell =>
            probe => Players.Agents.CastJudge.OpensOwnManaFlashback(probe.Ctx, probe.Spell);

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Controller.Game is not { } game) return ValueTask.CompletedTask;
            var cards = context.Controller.Zones.Graveyard.CardsView;
            var lifetime = game.Services.TurnState.UntilCleanup;
            // Giving an ability publishes no events and moves no objects. One pass fixes the set, and
            // storing the grant on each current object makes it fall away on a zone change (CR 400.7).
            for (var i = 0; i < cards.Count; i++)
                if (cards[i] is Card card && Includes(card))
                    card.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost, lifetime);
            return ValueTask.CompletedTask;
        }

        internal static bool Includes(Card card) =>
            CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery);
    }
}
