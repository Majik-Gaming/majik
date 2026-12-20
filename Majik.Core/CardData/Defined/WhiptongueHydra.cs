using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Defined;

[CardName(CardName)]
public static partial class WhiptongueHydra
{
    public const string CardName = "Whiptongue Hydra";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{5}{G}", 4, 4)
        .WithSubtype(CardSubtype.Lizard).WithSubtype(CardSubtype.Hydra)
        .WithKeyword("Reach")
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"),
            new EffectDef.DestroyAndPutCountersOnSelf(new Affected.Each(Selector.Permanents(
                ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasKeyword("Flying"))), CounterType.PlusOnePlusOne)));
}
