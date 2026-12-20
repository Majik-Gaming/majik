using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class PumpUntilEndOfTurnFamily
{
    internal const string ActivatedOtherTrample = "activated-other-trample";

    private static readonly TargetSpec OtherCreature = TargetPhraseFamily.Describe(
        new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 1, 1, new TargetRules(NotItsSource: true)));

    private static bool MayActivateOtherTrample(string text) => text.StartsWith('{')
        && text.Contains(": Another target creature gets +", StringComparison.Ordinal)
        && text.EndsWith(" and gains trample " + End, StringComparison.Ordinal);

    private static OtherTrampleActivation? ReadOtherTrample(CardEntity face, string line)
    {
        if (!MayActivateOtherTrample(line) || line.Contains('\n') || LineText.IsA(face, "Instant")
            || LineText.IsA(face, "Sorcery") || !ManaCostFamily.IsFixedCost(line[..line.IndexOf(':')])) return null;
        return Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line, face, out _) is { } frame
            && OtherTrampleActivation.From(frame) is { } shape && shape.Render() == line ? shape : null;
    }

    private static AbilitySourceCall? WriteOtherTrample(ActivatedAbilityDef frame, OtherTrampleActivation shape, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        if (TargetSpecSource.TryWrite(frame.Targets[0], writer) is not { } target || frame.Effect.SourceIn(writer) is not { } effect)
            return null;
        writer.Namespaces.Add("Majik.Core.CardText.Families");
        return AbilitySourceCall.Needing(
            $"Activated(static costs => costs.Mana({DefinitionLiterals.Literal(shape.Cost)}), static targets => targets.Target({target}),\n"
            + $"            {effect})", [.. writer.Namespaces]);
    }

    // "Another" excludes the activation's source, regardless of who controls either creature (CR 115.1c, 602.2b).
    private readonly record struct OtherTrampleActivation(string Cost, int Power, int Toughness)
    {
        internal string Parameters => FormattableString.Invariant($"{ActivatedOtherTrample};{Power};{Toughness};{Cost}");

        internal ActivatedAbilityDef ToFrame() => new(Seq.Of<CostDef>(new CostDef.Mana(Cost)), Seq.Of(OtherCreature),
            new EffectDef.Sequence(Seq.Of<EffectDef>(Pump(Power, Toughness),
                new EffectDef.GrantKeywords(new Affected.Target(0), Seq.Of(new AbilityDef.Keyword("Trample")), DurationDef.UntilEndOfTurn))),
            TimingDef.AnyTime);

        internal string Render() => Grammar.Engine.Start().Render(NodeKind.Ability, ToFrame());

        internal static OtherTrampleActivation? From(LineReading reading) =>
            reading.Family == FamilyName && reading.Self is null
            && reading.Parameters.Split(';') is [ActivatedOtherTrample, var power, var toughness, var cost]
            && CanonicalNumber(power, out var p) && CanonicalNumber(toughness, out var t) && ManaCostFamily.IsFixedCost(cost)
                ? new OtherTrampleActivation(cost, p, t) : null;

        internal static OtherTrampleActivation? From(ActivatedAbilityDef frame)
        {
            if (frame is not
                {
                    Costs: [CostDef.Mana mana],
                    Effect: EffectDef.Sequence
                    {
                        Steps: [EffectDef.ModifyPt { Power: QuantityDef.Fixed { Value: >= 0 } p,
                            Toughness: QuantityDef.Fixed { Value: >= 0 } t }, _],
                    },
                } || !ManaCostFamily.IsFixedCost(mana.Cost)) return null;

            var shape = new OtherTrampleActivation(mana.Cost, p.Value, t.Value);
            return frame == shape.ToFrame() ? shape : null;
        }
    }
}
