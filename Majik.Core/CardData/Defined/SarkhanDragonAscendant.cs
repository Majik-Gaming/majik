using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.CardData.Defined;

[CardName(CardName)]
public static partial class SarkhanDragonAscendant
{
    public const string CardName = "Sarkhan, Dragon Ascendant";

    private const string SelfName = "Sarkhan";
    private static readonly Affected.ThisObject Self = new(SelfName);

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{1}{R}", 2, 2)
        .WithSupertype(CardSupertype.Legendary)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Druid)
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(SelfName),
            new EffectDef.OptionalBehold(new BeholdQuality(CardSubtype.Dragon), "create a Treasure token", BotIntent.Ramp,
                new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Treasure))))
        .WithAbility(new TriggeredAbilityDef(
            new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardSubtype.Dragon)),
            new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.PutCounters(Self, CounterType.PlusOnePlusOne, 1),
                new EffectDef.AddSubtypeUntilEndOfTurn(Self, CardSubtype.Dragon),
                EffectDef.Grant(Self, "Flying")))));
}
