using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One counter on one creature the ability's controller chooses (CR 603.3d, 608.2b, 122.6).</summary>
internal sealed class ControlledCreatureCounterRow : TriggerInstructionRow
{
    private static readonly TargetSpec CreatureYouControl = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), 1, 1, TargetRules.None));

    private static readonly TargetSpec CreatureOrEnchantmentYouControl = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents((ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Enchantment))
            & ObjectFilter.YouControl), 1, 1, TargetRules.None));

    internal override string Id => "controlled-creature-counter";
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["put "];
    internal override bool MatchesJoined(EffectDef effect) => Matches(effect)
        || Placement(effect) is { Counter: var counter } && counter == CounterType.MinusOneMinusOne;
    internal override bool TakesJoined(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && (Takes(effect, targets) || One(targets, Zones.ZoneType.Battlefield)
            && target.Filter == Selector.Permanents(ObjectFilter.Is(CardType.Creature)));

    internal override bool Records(EffectDef effect) => MatchesJoined(effect);
    internal override bool Matches(EffectDef effect) => Placement(effect) is { Counter: var counter }
        && counter == CounterType.PlusOnePlusOne;

    private static EffectDef.PutCounters? Placement(EffectDef effect) => effect is EffectDef.PutCounters
    {
        Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null, NoEach: false },
        Count: 1,
    } put ? put : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && (target == CreatureYouControl || target == CreatureOrEnchantmentYouControl);

    internal override bool UsesOnlyController => true;
    internal override bool Joins(EffectDef effect) => false;
}
