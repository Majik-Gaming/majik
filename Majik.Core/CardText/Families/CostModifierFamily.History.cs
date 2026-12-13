using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed partial class CostModifierFamily
{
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
        return null;
    }

    private static string? RenderHistory(CostModifierDef node)
    {
        foreach (var (text, frame) in HistoryClauses)
            if (frame == node with { SourceParagraph = frame.SourceParagraph }) return text;
        return null;
    }
}
