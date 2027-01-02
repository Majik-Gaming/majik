using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The one named player creates the printed tokens (CR 111.2, 608.2b, 701.7a).</summary>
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
        if (grammar.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, creation) is
            { Count: QuantityDef.Fixed, Tapped: false, Investigate: false } tokens)
            return tokens with { Creator = new Affected.Target(grammar.DeclareTarget(TargetSpec.Player())) };
        return grammar.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, creation) is { } body
            && CreatureTokenEffectFamily.IsTargetPlayerBatch(body)
            ? body with { TargetCreator = new Affected.Target(grammar.DeclareTarget(TargetSpec.Player())) } : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell.Targets is [var target] && target == TargetSpec.Player() && spell.Effect switch
        {
            EffectDef.CreatePredefinedTokens
                { HasTargetPlayerCreator: true, Creator.Slot: 0, Tapped: false, Count: QuantityDef.Fixed { Value: >= 1 and <= 10 } } => true,
            EffectDef.CreateCreatureTokens { TargetCreator.Slot: 0 } tokens => CreatureTokenEffectFamily.CanWrite(tokens),
            _ => false,
        };
}
