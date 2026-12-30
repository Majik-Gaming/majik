using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Counter a target spell or ability (<see cref="StackTargetPhrase"/>) if it is still legal as this resolves
/// (CR 701.6a, 608.2b). "Unless its controller pays" offers the price to whoever controls the spell as this resolves
/// (CR 118.12a): the announced X, or a count the counter's own controller reads then (CR 107.3a, 109.5, 608.2h). Mana
/// abilities may be used, and {0} is still asked (CR 118.5, 605.3a). The exile clause needs a spell that was really
/// countered, and what else the card says happens either way (CR 608.2c, 701.6a).</summary>
internal sealed class CounterSpellRow : SpellInstructionRow
{
    private const string Verb = CounterInstructionRow.Verb;
    private const string Unless = " unless its controller pays ";
    private const string ExileClause = ". If that spell is countered this way, exile it instead of putting it into its owner's graveyard";

    internal override string Id => CounterInstructionRow.Partition;

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith(CounterInstructionRow.TargetPrefix, StringComparison.OrdinalIgnoreCase);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph)
        && paragraph.EndsWith(ExileClause + ".", StringComparison.Ordinal);

    internal static bool HasExileClause(string words) => words.EndsWith(ExileClause, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        var noun = words.Text[Verb.Length..];
        var exile = HasExileClause(noun);
        if (exile) noun = noun[..^ExileClause.Length];
        var unless = noun.IndexOf(Unless, StringComparison.Ordinal);
        var destination = exile ? ZoneType.Exile : ZoneType.Graveyard;
        if (unless < 0)
            return exile && StackTargetPhrase.ReadSpell(noun) is { } target
                ? new EffectDef.CounterSpell(grammar.DeclareTarget(target), destination) : null;
        var slot = grammar.Targets.Count;
        if (StackTargetPhrase.ReadSpell(noun[..unless]) is not { } spell
            || CounterManaWords.Read(words with { Text = noun[(unless + Unless.Length)..] }, grammar, slot) is not { } price)
            return null;
        var chosen = grammar.DeclareTarget(spell);
        return new EffectDef.MayPay(price, otherwise: new EffectDef.CounterSpell(chosen, destination),
            who: new Affected.StackTargetController(chosen), form: EffectDef.PaymentForm.Unless);
    }

    internal static bool HasPaymentWords(string words) => words.StartsWith(CounterInstructionRow.TargetPrefix, StringComparison.Ordinal)
        && words.Contains(Unless, StringComparison.Ordinal);

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (spell.Effect is not (EffectDef.CounterSpell { Destination: ZoneType.Exile }
                or EffectDef.MayPay { Otherwise: EffectDef.CounterSpell })
            || spell.Targets is not [var target] || CounterInstructionRow.PrintTarget(target) is not { } subject)
            return null;
        var counter = spell.Effect as EffectDef.CounterSpell;
        if (spell.Effect is EffectDef.MayPay
            {
                Form: EffectDef.PaymentForm.Unless, Then: null, Who: Affected.StackTargetController { Slot: 0 },
                Otherwise: EffectDef.CounterSpell unpaid, Price: var price,
            })
        {
            if (target.Filter is not SpellSelector || price.ResolutionManaWords(unpaid.Slot) is not { } cost) return null;
            subject += Unless + cost;
            counter = unpaid;
        }
        return counter is not { Slot: 0 } ? null : counter.Destination switch
        {
            ZoneType.Graveyard => subject,
            ZoneType.Exile when target.Filter is SpellSelector => subject + ExileClause,
            _ => null,
        };
    }
}
