using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Devourer of Destiny ({5}{C}{C}): "You may reveal this card from your opening hand. If you do, at the beginning of
/// your first upkeep, look at the top four cards of your library. You may put one of those cards back on top of your
/// library. Exile the rest. When you cast this spell, exile target permanent that's one or more colors."
/// </summary>
[CardName(CardName)]
public static partial class DevourerOfDestiny
{
    public const string CardName = "Devourer of Destiny";

    // CR 105.2: a permanent is one or more colors when it has any of the five.
    private static readonly ObjectFilter Colored = ObjectFilter.Is(ManaColor.White) | ObjectFilter.Is(ManaColor.Blue)
        | ObjectFilter.Is(ManaColor.Black) | ObjectFilter.Is(ManaColor.Red) | ObjectFilter.Is(ManaColor.Green);

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{5}{C}{C}", 6, 6)
        .WithSubtypes(CardSubtype.Eldrazi)
        // CR 103.6b, 603.7b.
        .WithAbility(new OpeningHandActionDef(OpeningHandMoment.YourFirstUpkeep,
            new EffectDef.ReorderLibraryTop(4)
            { Pick = new EffectDef.TopPick(EffectDef.LookDestination.Top, EffectDef.LookRemainder.Exile, May: true) }))
        // CR 113.6k, 601.2i: the cast trigger functions on the stack.
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.SelfCast(),
            new EffectDef.Exile(new Affected.Target(0)),
            Seq.Of(new TargetSpec(Selector.Permanents(ObjectFilter.Any & Colored), 1, 1, new TargetRules())
            { Description = "target permanent that's one or more colors" }))
        { FunctionsIn = ZoneType.Stack });
}
