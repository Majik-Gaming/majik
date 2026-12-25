using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>Both abilities look back at the departing creature (CR 603.10a) and
/// recheck their own graveyard object at resolution (CR 400.7, 603.4, 608.2a).</summary>
[CardName("Bridge from Below")]
public static class BridgeFromBelowFactory
{
    public const string CardName = "Bridge from Below";
    public const string PrintedManaCost = "{B}{B}{B}";

    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var card = new Enchantment(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        var creature = ObjectFilter.Is(CardType.Creature);
        Add(TriggerPlayer.You, creature & !ObjectFilter.Token,
            new EffectDef.CreateCreatureTokens(new QuantityDef.Fixed(1), 2, 2, ManaColor.Black, Seq.Of(CardSubtype.Zombie), default));
        Add(TriggerPlayer.AnOpponent, creature, new EffectDef.ExileSourceFromGraveyard());
        return card;

        void Add(TriggerPlayer whose, ObjectFilter what, EffectDef effect)
        {
            var when = new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer, what, DepartureEvent.PutIntoGraveyard)
                { GraveyardOf = whose };
            var frame = new TriggeredAbilityDef(when, effect)
            {
                FunctionsIn = ZoneType.Graveyard,
                If = new ConditionDef.SourceInZone(ZoneType.Graveyard),
            };
            card.AddAbility(frame.Build(card, owner));
        }
    }
}
