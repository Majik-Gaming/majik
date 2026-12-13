using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.CardData.Factories;

[CardName("Sheoldred, the Apocalypse")]
public static class SheoldredTheApocalypseFactory
{
    public static Creature Create(Player owner)
    {
        var card = new Creature("Sheoldred, the Apocalypse", "{2}{B}{B}", 4, 5,
            supertypes: [CardSupertype.Legendary], subtypes: [CardSubtype.Phyrexian, CardSubtype.Praetor]);
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(new KeywordAbility("Deathtouch", card, owner));

        // CR 109.5, 603.3a: a pending firing can still have the old controller.
        // Match each new draw against the current controller of the source.
        var ownDraw = new EventTriggerCondition<CardDrawnEvent>(static (e, ability) =>
            ReferenceEquals(e.Player, Triggers.You(ability, ability.Controller)));
        card.AddAbility(new TriggeredAbility(card, owner, ownDraw, effects:
        [
            Effect.WithContext("You gain 2 life", static ctx => Fx.GainLife(ctx.Controller, 2)),
        ]));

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
