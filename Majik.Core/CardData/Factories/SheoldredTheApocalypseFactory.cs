using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.CardData.Factories;

[CardName("Sheoldred, the Apocalypse")]
public static class SheoldredTheApocalypseFactory
{
    // The shared draw trigger: "you" is the controller as it triggers (CR 109.5, 603.3a).
    private static readonly TriggeredAbilityDef OwnDraw = new(
        new TriggerDef.PlayerDraws(TriggerPlayer.You), new EffectDef.GainLife(QuantityDef.Of(2)));

    public static Creature Create(Player owner)
    {
        var card = new Creature("Sheoldred, the Apocalypse", "{2}{B}{B}", 4, 5,
            supertypes: [CardSupertype.Legendary], subtypes: [CardSubtype.Phyrexian, CardSubtype.Praetor]);
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(new KeywordAbility("Deathtouch", card, owner));

        card.AddAbility(OwnDraw.Build(card, owner));

        // CR 603.2, 800.4a: preserve the drawing player on each firing.
        var opponentDraw = new EventTriggerCondition<CardDrawnEvent>(static (e, ability) =>
        {
            if (e.Player.HasLost || ReferenceEquals(e.Player, Triggers.You(ability, ability.Controller))) return false;
            ((TriggeredAbility)ability).SetTriggeringPlayer(e.Player);
            return true;
        });
        card.AddAbility(new TriggeredAbility(card, owner, opponentDraw, effects:
        [
            Effect.WithContext("They lose 2 life", static ctx =>
            {
                if (ctx.TriggeringPlayer is { HasLost: false } drawer) Fx.LoseLife(drawer, 2);
            }),
        ]));
        return card;
    }
}
