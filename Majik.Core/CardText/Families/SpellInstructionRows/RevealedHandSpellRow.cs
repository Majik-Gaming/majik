using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Read the dependent reveal, choice and move together. Any trailing instruction has its own effect (CR 608.2c).</summary>
internal sealed class RevealedHandSpellRow : SpellInstructionRow
{
    private const string Life = ". You lose ";
    private const string Scry = ". Scry ";

    internal override string Id => "revealed-hand";
    internal override bool Candidate(string paragraph) => RevealedHandWords.Starts(paragraph);
    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!RevealedHandWords.Starts(words.Text)) return null;
        var text = words.Text;
        var at = text.IndexOf(Life, StringComparison.Ordinal);
        EffectDef? after = null;
        if (at >= 0 && text.Length > at + Life.Length + " life".Length && text.EndsWith(" life", StringComparison.Ordinal)
            && int.TryParse(text.AsSpan(at + Life.Length, text.Length - at - Life.Length - " life".Length), out var life)
            && life > 0)
            after = new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(life));
        else if ((at = text.IndexOf(Scry, StringComparison.Ordinal)) >= 0
            && int.TryParse(text.AsSpan(at + Scry.Length), out var scry) && scry > 0)
            after = new EffectDef.LibraryLook(LibraryOperation.Scry, QuantityDef.Of(scry));
        if (RevealedHandWords.Read(after is null ? text : text[..at]) is not var (filter, target, to)) return null;
        var choose = new EffectDef.ChooseFromRevealedHand(grammar.DeclareTarget(target), filter, to);
        return after is null ? choose : new EffectDef.Instructions(Seq.Of<EffectDef>(choose, after))
            { Joins = Seq.Of(EffectDef.StepJoin.Sentence) };
    }

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (spell.Targets is not [var target]) return null;
        if (spell.Effect is EffectDef.ChooseFromRevealedHand { Slot: 0 } choice)
            return RevealedHandWords.Write(choice, target);
        if (spell.Effect is not EffectDef.Instructions
            {
                Joins: [EffectDef.StepJoin.Sentence], Subjects.Count: 0,
                Steps: [EffectDef.ChooseFromRevealedHand { Slot: 0 } first, var next],
            } || RevealedHandWords.Write(first, target) is not { } head) return null;
        return next switch
        {
            EffectDef.LoseLife { Who: LifeLosers.You, They: false, Amount: QuantityDef.Fixed { Value: var life } }
                => head + Life + DefinitionLiterals.Number(life) + " life",
            EffectDef.LibraryLook { Operation: LibraryOperation.Scry, Count: QuantityDef.Fixed { Value: var scry } }
                => head + Scry + DefinitionLiterals.Number(scry),
            _ => null,
        };
    }
}
