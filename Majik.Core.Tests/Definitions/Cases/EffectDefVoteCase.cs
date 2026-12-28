using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefVoteCase : RecordCase<EffectDef.Vote>
{
    private static EffectDef Then => new EffectDef.Draw(QuantityDef.Of(1));

    protected override EffectDef.Vote Make() => new(Seq.Of("wild", "free"), Then);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.Vote(Seq.Of("free", "wild"), Then),
        new EffectDef.Vote(Seq.Of("wild", "free"), new EffectDef.Draw(QuantityDef.Of(2))),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.Vote(Seq.Of("wild"), Then)),
        Refuse(() => new EffectDef.Vote(Seq.Of("wild", "Wild"), Then)),
        Refuse(() => new EffectDef.Vote(Seq.Of("wild", " "), Then)),
        Refuse(() => new EffectDef.Vote(Seq.Of("wild", "free"), null!)),
    ];
}
