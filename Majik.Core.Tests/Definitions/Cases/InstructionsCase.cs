using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class InstructionsCase : RecordCase<EffectDef.Instructions>
{
    protected override EffectDef.Instructions Make() => new(Seq.Of<EffectDef>(
        new EffectDef.Draw(QuantityDef.Of(2)), new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(2))))
    {
        Joins = Seq.Of(EffectDef.StepJoin.And),
    };

    // The printed words between the steps and the subjects they print are part of the record (CR 608.2c).
    internal override IEnumerable<object> Different() =>
    [
        Make() with { Joins = Seq.Of(EffectDef.StepJoin.CommaThen) },
        Make() with { Subjects = Seq.Of(EffectDef.StepSubject.Usual, EffectDef.StepSubject.Shared) },
    ];

    private const string First = """{"effect":{"$type":"Draw","count":2}""";

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        new(() => new EffectDef.Instructions(Make().Steps) { Joins = Seq.Of(EffectDef.StepJoin.And, EffectDef.StepJoin.And) },
            """{"steps":[""" + First + ""","join":"And"},{"effect":{"$type":"Draw","count":1},"join":"And"}]}"""),
        RefuseSubjects(Seq.Of(EffectDef.StepSubject.Shared),
            """{"steps":[""" + First + ""","subject":"Shared"}]}"""),
        RefuseSubjects(Seq.Of(EffectDef.StepSubject.Usual, EffectDef.StepSubject.Usual),
            """{"steps":[""" + First + """},{"effect":{"$type":"Draw","count":1}}]}"""),
    ];

    private RefusedDefinition RefuseSubjects(Seq<EffectDef.StepSubject> subjects, string text) =>
        new(() => new EffectDef.Instructions(Make().Steps) { Joins = Make().Joins, Subjects = subjects }, text);
}
