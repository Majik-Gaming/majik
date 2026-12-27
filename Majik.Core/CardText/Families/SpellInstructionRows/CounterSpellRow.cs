using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Counter a target spell or ability (<see cref="StackTargetPhrase"/>) if it is still legal as this resolves
/// (CR 701.6a, 608.2b).</summary>
internal sealed class CounterSpellRow : SpellInstructionRow
{
    private const string Verb = "counter ";
    private const string ExileClause = ". If that spell is countered this way, exile it instead of putting it into its owner's graveyard";

    internal override string Id => "counter";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Counter target ", StringComparison.Ordinal);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph)
        && paragraph.EndsWith(ExileClause + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        var noun = words.Text[Verb.Length..];
        if (noun.EndsWith(ExileClause, StringComparison.Ordinal))
            return StackTargetPhrase.ReadSpell(noun[..^ExileClause.Length]) is { } exileTarget
                ? new EffectDef.CounterSpell(grammar.DeclareTarget(exileTarget), ZoneType.Exile) : null;
        return StackTargetPhrase.Read(noun) is { } target ? new EffectDef.CounterSpell(grammar.DeclareTarget(target)) : null;
    }

    internal override bool Accepts(SpellDef spell) => spell is
        { Targets: [var target], Effect: EffectDef.CounterSpell { Slot: 0, Destination: var zone } }
        && (zone == ZoneType.Graveyard || zone == ZoneType.Exile && target.Filter is SpellSelector)
        && StackTargetPhrase.Print(target) is { } printed && StackTargetPhrase.Read(printed) == target;

    internal override string Render(SpellDef spell) => Verb + StackTargetPhrase.Print(spell.Targets[0])
        + (spell.Effect is EffectDef.CounterSpell { Destination: ZoneType.Exile } ? ExileClause : "");
}
