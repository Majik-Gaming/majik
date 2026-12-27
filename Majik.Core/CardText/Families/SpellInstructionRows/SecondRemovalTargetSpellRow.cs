using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>One required permanent and up to one distinct other permanent (CR 115.3, 115.7, 601.2c).
/// A single destroy clause acts on both together. The additional exile sentence is a second action (CR 608.2c–d).</summary>
internal sealed class SecondRemovalTargetSpellRow : SpellInstructionRow
{
    internal const string Partition = "second-removal-target";
    private const string Exile = "exile ";
    private const string Destroy = "destroy ";
    private const string MainPhase = ". If you cast this spell during your main phase, you may exile ";
    private const string Together = " and ";
    private const string Other = "up to one other target ";

    internal override string Id => Partition;

    internal override bool Candidate(string paragraph) =>
        (paragraph.StartsWith("Exile target ", StringComparison.Ordinal) || paragraph.StartsWith("Destroy target ", StringComparison.Ordinal))
        && paragraph.Contains(Other, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        var exile = text.StartsWith(Exile, StringComparison.Ordinal);
        if (!exile && !text.StartsWith(Destroy, StringComparison.Ordinal)) return null;
        var verb = exile ? Exile : Destroy;
        var join = exile ? MainPhase : Together;
        var split = text.IndexOf(join + Other, StringComparison.Ordinal);
        if (split <= verb.Length) return null;
        var first = grammar.Read<TargetSpec>(NodeKind.Filter, words with { Text = text[verb.Length..split] });
        var second = grammar.Read<TargetSpec>(NodeKind.Filter, words with { Text = text[(split + join.Length)..] });
        if (first is not { Min: 1, Max: 1, Rules: { NotItsSource: false }, Filter: ZoneSelector { Zone: ZoneType.Battlefield } }
            || second is not { Min: 0, Max: 1, Rules: { NotItsSource: true }, Filter: ZoneSelector { Zone: ZoneType.Battlefield } })
            return null;

        var firstSlot = grammar.DeclareTarget(first);
        // In this sentence "other" compares two targets. The source is a spell on the stack.
        var secondSlot = grammar.DeclareTarget(second with { Rules = new TargetRules(DistinctFromRequest: firstSlot) });
        var who = new Affected.TargetGroup(Seq.Of(firstSlot, secondSlot));
        return exile ? new EffectDef.Exile(who) { MayExileSecondInOwnMain = true } : new EffectDef.Destroy(who);
    }

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (spell is not
            {
                Targets:
                [
                    { Min: 1, Max: 1, Rules: { NotItsSource: false, DistinctFromRequest: null },
                        Filter: ZoneSelector { Zone: ZoneType.Battlefield } } first,
                    { Min: 0, Max: 1, Rules: { NotItsSource: false, DistinctFromRequest: 0 },
                        Filter: ZoneSelector { Zone: ZoneType.Battlefield } } second,
                ],
            }) return null;

        return spell.Effect switch
        {
            EffectDef.Exile { Who: Affected.TargetGroup { Slots: [0, 1] }, MayExileSecondInOwnMain: true, ForLinked: false }
                => Exile + TargetPhraseFamily.Print(first) + MainPhase + TargetPhraseFamily.Print(second),
            EffectDef.Destroy { Who: Affected.TargetGroup { Slots: [0, 1] }, CantBeRegenerated: false }
                => Destroy + TargetPhraseFamily.Print(first) + Together + TargetPhraseFamily.Print(second),
            _ => null,
        };
    }
}
