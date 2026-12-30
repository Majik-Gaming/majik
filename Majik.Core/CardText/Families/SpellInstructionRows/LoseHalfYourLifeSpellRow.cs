using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"You lose half your life, rounded up", as a step of a spell (CR 107.1a, 119.3).</summary>
internal sealed class LoseHalfYourLifeSpellRow : SpellInstructionRow
{
    private const string Words = "you lose half your life, rounded up";

    internal override string Id => "lose-half-your-life";

    internal override bool JoinsSteps => true;

    internal override bool Candidate(string paragraph) =>
        paragraph.Contains("half your life", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text == Words
            ? new EffectDef.LoseLife(LifeLosers.You, new QuantityDef.HalfYourLifeRoundedUp()) : null;

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.LoseLife { Who: LifeLosers.You, Amount: QuantityDef.HalfYourLifeRoundedUp } }
            ? Words : null;
}
