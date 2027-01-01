using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A state trigger on the source's own counters (CR 603.8) with "exile it. If you do, you gain N life"
/// (CR 608.2c). It is no event row: a state trigger whose instruction leaves the state as it was triggers again without
/// end, so an instruction that is right after an event is not one after a state. Each needs a game of its own here.</summary>
internal sealed class SelfCounterStateRow : TriggerOwnEventRow
{
    internal const string Name = "self-counter-state-exile-life";
    private const string ExileIt = "exile it. If you do, ";

    internal override string Id => Name;

    internal override bool Reserves(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.SelfCounterState || frame.Effect is EffectDef.IfYouDo { Act.Who: Affected.ThisObject };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.SelfCounterState,
        Effect: EffectDef.IfYouDo
        {
            Act.Who: Affected.ThisObject { PrintedReference: "it" },
            Then: EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: > 0 } },
        },
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0, RequiredAnchor: null,
    };

    internal override TriggeredAbilityDef? Read(TriggeredWordsAfter words)
    {
        if (words.Trigger is not TriggerDef.SelfCounterState || !words.Effect.StartsWith(ExileIt, StringComparison.Ordinal)
            || Grammar.Engine.Start(words.Phrase.Card).Read<EffectDef.GainLife>(NodeKind.Effect,
                new Phrase(words.Effect[ExileIt.Length..], words.Phrase.Card)) is not { } gain) return null;
        var frame = new TriggeredAbilityDef(words.Trigger, new EffectDef.IfYouDo(new EffectDef.Exile(new Affected.ThisObject("it")), gain))
            { Word = words.Word, If = words.Condition };
        return Accepts(frame) ? frame : null;
    }

    internal override string? Render(TriggeredAbilityDef frame) => Accepts(frame)
        ? ExileIt + Grammar.Engine.Start(null).Render(NodeKind.Effect, ((EffectDef.IfYouDo)frame.Effect).Then) : null;
}
