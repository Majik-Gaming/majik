using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>A spell that exiles a graveyard card and then reads its type ("If it was a creature card, ... Otherwise,
/// ..."; CR 608.2c, 608.2h). The words lean on the exile, so a row reads the whole paragraph.</summary>
internal sealed class ExileGraveyardByTypeSpellRow : SpellInstructionRow
{
    private static readonly ExileGraveyardByTypeRow Shared = new();

    internal override string Id => "exile-graveyard-by-type";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Exile target card from a graveyard. If it was a ", StringComparison.Ordinal);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        grammar is Grammar.Session session ? Shared.Read(words, session) : null;

    internal override bool Accepts(SpellDef spell) => spell.Kicked is null && spell.Targets is [var target]
        && Shared.Matches(spell.Effect) && Shared.Takes(spell.Effect, [target]);

    internal override string? Render(SpellDef spell)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets(spell.Targets);
        return Shared.Render(spell.Effect, session);
    }
}
