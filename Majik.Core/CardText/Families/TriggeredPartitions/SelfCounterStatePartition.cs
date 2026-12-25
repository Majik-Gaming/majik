using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A state trigger on the source's own counters (CR 603.8) whose instruction is "exile it. If you do, you gain N
/// life" (CR 608.2c).</summary>
internal sealed class SelfCounterStatePartition : TriggeredLinePartition
{
    internal const string Name = "self-counter-state-exile-life";
    private const string ExileIt = "exile it. If you do, ";

    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.SelfCounterState || frame.Effect is EffectDef.IfYouDo;

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.SelfCounterState,
        Effect: EffectDef.IfYouDo
        {
            Act.Who: Affected.ThisObject { PrintedReference: "it" },
            Then: EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: > 0 } },
        },
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0,
    };

    internal static (TriggeredAbilityDef, IReadOnlyList<Targeting.TargetSpec>)? Read(Phrase effect, Grammar.Session session,
        TriggerDef trigger, string? word, ConditionDef? condition)
    {
        if (word is not null || condition is not null || !effect.Text.StartsWith(ExileIt, StringComparison.Ordinal)
            || session.Read<EffectDef.GainLife>(NodeKind.Effect, effect with { Text = effect.Text[ExileIt.Length..] })
                is not { } gain || session.Targets.Count != 0) return null;
        var act = new EffectDef.Exile(new Affected.ThisObject("it"));
        return (new TriggeredAbilityDef(trigger, new EffectDef.IfYouDo(act, gain)), []);
    }

    internal static string? Render(TriggeredAbilityDef frame, IRenderer renderer) =>
        frame.Effect is EffectDef.IfYouDo done ? ExileIt + renderer.Render(NodeKind.Effect, done.Then) : null;
}
