using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One required target and a separately chosen group of other targets (CR 115.3, 120.4, 603.3d).</summary>
internal sealed class SeparateTargetDamageRow : TriggerInstructionRow
{
    private const string Join = " and ";
    private const string Other = "each of up to ";
    private const string Tail = " other targets";

    internal const string Partition = "separate-target-damage";
    internal override string Id => Partition;

    internal override bool Records(EffectDef effect) => effect is EffectDef.DealDamageTogether;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.DealDamageTogether
    {
        First: { Recipient: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
            PrintedSource.Length: > 0, Amount: QuantityDef.Fixed { Value: > 0 }, Dealer: null, Players: DamagedPlayers.None },
        Second: { Recipient: Affected.Target { Slot: 1, Distributive: true, JoinedSource: null },
            PrintedSource: null, Amount: QuantityDef.Fixed { Value: > 0 }, Dealer: null, Players: DamagedPlayers.None },
    };

    internal override TriggerOffer Needs(EffectDef effect) =>
        Named(((EffectDef.DealDamageTogether)effect).First.PrintedSource, TriggerOffer.Source);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var first, { Max: > 1 and <= 5 } second] && first == TargetSpec.AnyTarget()
        && second == OtherDamageTargets(second.Max, 0);

    // CR 115.3, 601.2c: a separate optional request for any damageable target except the first pick.
    internal static TargetSpec OtherDamageTargets(int count, int first) =>
        TargetSpec.Target($"up to {LineText.NumberWord(count)}{Tail}", min: 0, max: count).DistinctFrom(first);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!text.EndsWith(Tail, StringComparison.Ordinal)) return null;
        var join = text.LastIndexOf(Join, StringComparison.Ordinal);
        if (join < 0 || SourceDamagePhrase.Read(text[..join]) is not
                ({ } self, QuantityDef.Fixed first, "any target")
            || !(self == "it" ? phrase.Referent is Referent.Source or Referent.DepartedSource
                : SelfReference.IsWholeReference(self, phrase.Card))
            || SourceDamagePhrase.Read(self + SourceDamagePhrase.Deals + text[(join + Join.Length)..]) is not
                (_, QuantityDef.Fixed second, { } others)
            || !others.StartsWith(Other, StringComparison.Ordinal)) return null;
        var count = LineText.NumberOf(others[Other.Length..^Tail.Length]);
        if (count is < 2 or > 5) return null;
        var primary = session.DeclareTarget(TargetSpec.AnyTarget());
        var rest = session.DeclareTarget(OtherDamageTargets(count, primary));
        return new EffectDef.DealDamageTogether(
            new(new Affected.Target(primary), first) { PrintedSource = self },
            new(new Affected.Target(rest, Distributive: true), second));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.DealDamageTogether batch && renderer.Target(1) is { } other
            ? SourceDamagePhrase.Print(batch.First.PrintedSource!, batch.First.Amount, "any target")
                + Join + DefinitionLiterals.Number(((QuantityDef.Fixed)batch.Second.Amount).Value)
                + SourceDamagePhrase.To + "each of " + other.Description
            : null;
}
