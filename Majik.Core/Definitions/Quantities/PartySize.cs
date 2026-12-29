using System.Numerics;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 700.8. Each creature occupies at most one of the four roles, maximizing the size of the party.</summary>
    internal sealed record PartySize : QuantityDef
    {
        internal override bool CanReadForPlayer => true;
        internal override int Evaluate(EffectContext context) => For(context.Controller);
        internal override string CountedNoun(bool plural) => plural ? "creatures in your party" : "creature in your party";
        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.PartySize()";

        internal override int For(Player you)
        {
            // Bit n says the set of roles encoded by n can be filled. Only extend the sets
            // reachable before this creature, so a creature with several roles fills at most one.
            var reachable = 1;
            var cards = you.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Card { IsPresentOnBattlefield: true } card
                    || !CurrentCharacteristics.HasType(card, CardType.Creature)) continue;

                var next = reachable;
                if (CurrentCharacteristics.HasSubtype(card, CardSubtype.Cleric)) next |= (reachable & 0x5555) << 1;
                if (CurrentCharacteristics.HasSubtype(card, CardSubtype.Rogue)) next |= (reachable & 0x3333) << 2;
                if (CurrentCharacteristics.HasSubtype(card, CardSubtype.Warrior)) next |= (reachable & 0x0f0f) << 4;
                if (CurrentCharacteristics.HasSubtype(card, CardSubtype.Wizard)) next |= (reachable & 0x00ff) << 8;
                if ((next & 0x8000) != 0) return 4;
                reachable = next;
            }

            var best = 0;
            for (uint roles = 1; roles < 15; roles++)
                if ((reachable & (1 << (int)roles)) != 0) best = Math.Max(best, BitOperations.PopCount(roles));
            return best;
        }
    }
}
