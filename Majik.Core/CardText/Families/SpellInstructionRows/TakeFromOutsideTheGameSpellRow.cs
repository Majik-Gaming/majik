using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Take a card you own from outside the game, as a spell or a step of one (CR 400.11b, 608.2d).</summary>
internal sealed class TakeFromOutsideTheGameSpellRow : SpellInstructionRow
{
    internal override string Id => "take-from-outside-the-game";
    internal override bool JoinsSteps => true;
    internal override bool Candidate(string paragraph) => paragraph.Contains("outside the game", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef.TakeFromOutsideTheGame>(NodeKind.Effect, words);

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.TakeFromOutsideTheGame take }
            ? TakeFromOutsideTheGameEffectFamily.Print(take) : null;
}
