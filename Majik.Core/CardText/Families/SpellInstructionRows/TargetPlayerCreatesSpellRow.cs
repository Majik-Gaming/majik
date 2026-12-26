using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The one named player creates a batch of ordinary predefined tokens (CR 111.2, 608.2b, 701.7a).</summary>
internal sealed class TargetPlayerCreatesSpellRow : SpellInstructionRow
{
    private const string Before = "target player creates ";

    internal override string Id => "target-player-creates";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Target player creates ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith(Before, StringComparison.Ordinal)) return null;
        var creation = words with { Text = "create " + words.Text[Before.Length..] };
        return grammar.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, creation) is
            { Count: QuantityDef.Fixed, Tapped: false, Investigate: false } tokens
            ? tokens with { Creator = new Affected.Target(grammar.DeclareTarget(TargetSpec.Player())) } : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.CreatePredefinedTokens
        {
            HasTargetPlayerCreator: true, Creator.Slot: 0, Tapped: false, Count: QuantityDef.Fixed { Value: >= 1 and <= 10 },
        } } && target == TargetSpec.Player();
}
