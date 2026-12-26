using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Goad a group of creatures without targeting, using the resolving spell's controller (CR 109.5, 701.15).</summary>
internal sealed class GroupGoadSpellRow : SpellInstructionRow
{
    internal const string Name = "group-goad";

    internal override string Id => Name;

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Goad all ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.StartsWith("goad all ", StringComparison.Ordinal)
            ? grammar.Read<EffectDef.Goad>(NodeKind.Effect, words) : null;

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.Goad goad } ? TargetedGoadEffectFamily.GroupWords(goad) : null;
}
