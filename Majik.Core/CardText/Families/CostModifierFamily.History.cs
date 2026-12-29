using System.Globalization;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed partial class CostModifierFamily
{
    private const string TaxHead = "Each spell a player casts costs ";
    private const string TaxTail = " more to cast for each other spell that player has cast this turn.";
    private const string FirstCreatureHead = "The first creature spell you cast each turn costs ";
    private const string FirstCreatureTail = " less to cast.";

    private static CostModifierDef? ReadHistory(string line)
    {
        if (ManaBetween(line, TaxHead, TaxTail) is { } tax)
            return new(ModifierLifetime.Battlefield, AffectedCaster.Any, CostCondition.Always, CostOperation.Increase, tax,
                Amount: new CostAmount.SpellsCast(CostSpellHistory.Any));
        if (ManaBetween(line, FirstCreatureHead, FirstCreatureTail) is { } reduction)
            return new(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, reduction,
                new CostSpellFilter.Type(CardType.Creature), new CostAmount.SpellsCast(CostSpellHistory.Creature, Exactly: 0));
        return null;
    }

    private static int? ManaBetween(string line, string head, string tail) =>
        line.Length > head.Length + tail.Length + 2
        && line.StartsWith(head, StringComparison.Ordinal) && line.EndsWith(tail, StringComparison.Ordinal)
        && line[head.Length] == '{' && line[^(tail.Length + 1)] == '}' && line[head.Length + 1] != '0'
        && int.TryParse(line.AsSpan(head.Length + 1, line.Length - head.Length - tail.Length - 2),
            NumberStyles.None, CultureInfo.InvariantCulture, out var mana) ? mana : null;

    private static string? RenderHistory(CostModifierDef frame)
    {
        if (frame.Lifetime != ModifierLifetime.Battlefield) return null;
        var mana = $"{{{DefinitionLiterals.Number(frame.Generic)}}}";
        var printed = frame.Operation switch
        {
            CostOperation.Increase => TaxHead + mana + TaxTail,
            CostOperation.Reduce => FirstCreatureHead + mana + FirstCreatureTail,
            _ => null,
        };
        return printed is not null && ReadHistory(printed) == frame with { SourceParagraph = null } ? printed : null;
    }
}
