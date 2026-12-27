using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed partial class CostModifierFamily
{
    private static readonly CostAmount OpponentsAttacked = new CostAmount.OpponentsAttackedThisTurn();

    [GeneratedRegex(@"\AThis spell costs \{(?<amount>[1-9][0-9]*)\} less to cast for each opponent you attacked this turn\.\z")]
    private static partial Regex AttackedOpponentsWording();

    internal static int? ReadAttackedOpponentsReduction(string line)
    {
        if (!line.EndsWith(" for each opponent you attacked this turn.", StringComparison.Ordinal)) return null;
        var match = AttackedOpponentsWording().Match(line);
        return match.Success && int.TryParse(match.Groups["amount"].ValueSpan, NumberStyles.None,
            CultureInfo.InvariantCulture, out var amount) ? amount : null;
    }

    internal static CostModifierDef AttackedOpponentsReduction(int amount) =>
        SpellReduction(amount, OpponentsAttacked);

    internal static string PrintAttackedOpponentsReduction(int amount) =>
        $"This spell costs {{{DefinitionLiterals.Number(amount)}}} less to cast for each opponent you attacked this turn.";

    // Whole printed abilities that read what a player has cast or discarded this turn (CR 601.2f).
    private static readonly (string Text, CostModifierDef Frame)[] HistoryClauses =
    [
        ("Each spell a player casts costs {1} more to cast for each other spell that player has cast this turn.",
            new(ModifierLifetime.Battlefield, AffectedCaster.Any, CostCondition.Always, CostOperation.Increase, 1,
                Amount: new CostAmount.SpellsCast(CostSpellHistory.Any))),
        ("The first creature spell you cast each turn costs {2} less to cast.",
            new(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, 2,
                new CostSpellFilter.Type(CardType.Creature), new CostAmount.SpellsCast(CostSpellHistory.Creature, Exactly: 0))),
        ("This spell costs {U} less to cast for each instant and sorcery spell you've cast this turn.",
            new(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, 0,
                Amount: new CostAmount.SpellsCast(CostSpellHistory.InstantOrSorcery)) { Pips = new(Blue: 1) }),
        ("This spell costs {2}{U} less to cast if you've cast an instant or sorcery spell this turn.",
            new(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, 2,
                Amount: new CostAmount.SpellsCast(CostSpellHistory.InstantOrSorcery, AtLeast: 1)) { Pips = new(Blue: 1) }),
        ("This spell costs {2} less to cast for each card you've cycled or discarded this turn.",
            new(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, 2,
                Amount: new CostAmount.CardsDiscarded())),
    ];

    private static CostModifierDef? ReadHistory(string line)
    {
        foreach (var (text, frame) in HistoryClauses)
            if (text == line) return frame;
        return ReadAttackedOpponentsReduction(line) is { } amount ? AttackedOpponentsReduction(amount) : null;
    }

    private static string? RenderHistory(CostModifierDef node)
    {
        if (node is { Generic: > 0 and var amount, Amount: CostAmount.OpponentsAttackedThisTurn }
            && node with { SourceParagraph = null } == AttackedOpponentsReduction(amount))
            return PrintAttackedOpponentsReduction(amount);
        foreach (var (text, frame) in HistoryClauses)
            if (frame == node with { SourceParagraph = frame.SourceParagraph }) return text;
        return null;
    }
}
