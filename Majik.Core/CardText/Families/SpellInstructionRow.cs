using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// One instruction of <see cref="InstructionSpellFamily"/>: the exact effect and target shape it is. Each row is its own
/// file under <c>SpellInstructionRows</c>, found by reflection, so a new one edits no shared list. It needs a game of its own
/// shape in the family's proof, under its <see cref="Id"/>, before a card is claimed by it.
/// </summary>
internal abstract class SpellInstructionRow
{
    /// <summary>The row's partition of the family, and the first term of its citations.</summary>
    internal abstract string Id { get; }

    /// <summary>A cheap test of the printed paragraph. It allocates nothing.</summary>
    internal abstract bool Candidate(string paragraph);

    /// <summary>The instruction of <paramref name="words"/>, its targets declared in <paramref name="grammar"/>, or null.</summary>
    internal abstract EffectDef? Read(Phrase words, IGrammar grammar);

    /// <summary>The whole spell of <paramref name="words"/> for a row whose spell is more than one instruction with its
    /// targets (<see cref="SpellDef.Kicked"/>), and the words it names its card by, or null. Such a row checks its own
    /// words, part by part.</summary>
    internal virtual (SpellDef Spell, string? Self)? ReadSpell(string words, CardEntity face) => null;

    /// <summary>Whether the row's instruction is also a step of a line of several (<see cref="SpellStepReader"/>): it reads
    /// nothing an earlier step did, names no target, and the joined games play it.</summary>
    internal virtual bool JoinsSteps => false;

    /// <summary>Whether the row's spells are those with a kicked form; no other row takes one.</summary>
    internal virtual bool ReadsKicked => false;

    /// <summary>Whether this row reads the whole paragraph, including words that lean on an earlier instruction.</summary>
    internal virtual bool ReadsLeaning(string paragraph) => ReadsKicked && Candidate(paragraph);

    /// <summary>Whether all references in this row's paragraph are resolved by the paragraph itself.</summary>
    internal virtual bool ReferencesStayInParagraph => false;

    /// <summary>Whether the spell's effect and targets are the row's.</summary>
    internal abstract bool Accepts(SpellDef spell);

    /// <summary>The words of a spell the row accepts, written from its records, or null for the grammar to write them.</summary>
    internal virtual string? Render(SpellDef spell) => null;

    /// <summary>The instruction's words when they name the spell itself (CR 201.5).</summary>
    internal virtual string? Render(SpellDef spell, string self) => Render(spell);

    /// <summary><paramref name="words"/> as <see cref="Render"/> writes them, when the row reads a second printed wording of
    /// the same instruction.</summary>
    internal virtual string Canonical(string words) => words;

    internal static ImmutableArray<SpellInstructionRow> All { get; } = Discover();

    private static ImmutableArray<SpellInstructionRow> Discover()
    {
        var found = typeof(SpellInstructionRow).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsSubclassOf(typeof(SpellInstructionRow)))
            .Select(type => (SpellInstructionRow)Activator.CreateInstance(type, nonPublic: true)!)
            .OrderBy(row => row.Id, StringComparer.Ordinal)
            .ToImmutableArray();
        if (found.Select(row => row.Id).Distinct(StringComparer.Ordinal).Count() != found.Length)
            throw new InvalidOperationException("Two spell instruction rows have one id.");
        return found;
    }
}
