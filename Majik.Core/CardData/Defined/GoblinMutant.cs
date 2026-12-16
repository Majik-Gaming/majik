using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Defined;

// Hand-written: its blocking line's family has no definition form, so generate-definitions refuses the card.
[CardName(CardName)]
public static partial class GoblinMutant
{
    public const string CardName = "Goblin Mutant";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{2}{R}{R}", 5, 3)
        .WithSubtypes(CardSubtype.Goblin, CardSubtype.Mutant)
        .WithKeyword("Trample")
        .WithAbility(RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any,
            ObjectFilter.For(PlayerRef.DefendingPlayer,
                ObjectFilter.YouControlA((ObjectFilter.Is(CardType.Creature) & !ObjectFilter.Tapped) & ObjectFilter.PowerAtLeast(3)))))
        .WithAbility(RuleEffects.CantBlockCreatures(Selector.Source,
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(3)));
}
