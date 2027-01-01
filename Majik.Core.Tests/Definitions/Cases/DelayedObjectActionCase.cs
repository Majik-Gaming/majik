using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DelayedObjectActionCase : RecordCase<EffectDef.DelayedObjectAction>
{
    protected override EffectDef.DelayedObjectAction Make() => new(TokenFateAction.ReturnToHand, TokenFateTiming.EndOfCombat,
        Seq.Of<Affected>(new Affected.TriggeringPermanent("it"), new Affected.ThisObject("this Aura"))) { Plural = true };

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Action = TokenFateAction.Destroy },
        Make() with { Timing = TokenFateTiming.NextEndStep },
        Make() with { Subjects = Seq.Of<Affected>(new Affected.ThisObject("this Aura")) },
        Make() with { Plural = false },
        Make() with { TimingFirst = true },
    ];
}
