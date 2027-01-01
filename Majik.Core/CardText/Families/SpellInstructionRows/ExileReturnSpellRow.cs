using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Exile up to two target creatures you control, then return those cards to the battlefield under their owner's
/// control.", at once or at the next end step (CR 400.7, 603.7a): the phrase is <see cref="ExileReturnPhrase"/>'s.</summary>
internal sealed class ExileReturnSpellRow : SpellInstructionRow
{
    internal override string Id => "exile-return";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Exile ", StringComparison.Ordinal) && paragraph.Contains(" to the battlefield", StringComparison.Ordinal);

    internal override bool JoinsSteps => true;

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (words.AsStep && (!words.Text.StartsWith("exile target ", StringComparison.Ordinal)
            || !words.Text.EndsWith(", then return it to the battlefield under your control", StringComparison.Ordinal)))
            return null;
        return ExileReturnPhrase.Read(words, grammar);
    }

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (spell.Effect is not EffectDef.ExileThenReturn effect || spell.Targets.Count != 1) return null;
        var session = Grammar.Engine.Start();
        session.UseTargets([.. spell.Targets]);
        try { return ExileReturnPhrase.Write(effect, session); }
        catch (InvalidOperationException) { return null; }
    }
}
