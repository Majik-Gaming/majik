using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>One target word names up to one permanent per opponent as cast (CR 601.2c).
/// The ordinary destroy instruction takes the surviving picks together (CR 608.2b, 701.8a).</summary>
internal sealed class PerOpponentRemovalSpellRow : SpellInstructionRow
{
    internal const string Partition = "per-opponent-removal";
    private const string Prefix = "for each opponent, destroy ";
    private const string Suffix = " that player controls";

    internal override string Id => Partition;

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("For each opponent, destroy up to one target ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text.AsSpan();
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var target = text[Prefix.Length..^Suffix.Length];
        if (target.Contains("control", StringComparison.Ordinal)
            || grammar.Read<TargetSpec>(NodeKind.Filter, words with { Text = target.ToString() }) is not
                { Min: 0, Max: 1, Filter: ZoneSelector { Zone: ZoneType.Battlefield } } spec) return null;
        return new EffectDef.Destroy(new Affected.Target(grammar.DeclareTarget(spec.ForEachOpponent()), Distributive: true));
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is
        {
            Targets: [{ EachOpponent: true }],
            Effect: EffectDef.Destroy
            {
                Who: Affected.Target { Slot: 0, Distributive: true, JoinedSource: null, NoEach: false },
                CantBeRegenerated: false,
            },
        };

    internal override string? Render(SpellDef spell) => Prefix + TargetPhraseFamily.Print(spell.Targets[0]) + Suffix;
}
