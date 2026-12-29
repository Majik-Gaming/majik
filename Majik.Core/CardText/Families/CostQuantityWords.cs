using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Read an amount that has a player and a game position, before any instruction resolves (CR 601.2f).</summary>
internal static class CostQuantityWords
{
    internal static QuantityDef? Read(string words, bool singular, CardEntity? card)
    {
        if (singular)
        {
            if (CountQuantityFamily.Counted(words, plural: false) is { CanReadForPlayer: true } count) return count;
            return CountNoun.Read(words, plural: false, asItResolves: true, andOr: true) is { } group
                && LiveCanRead(group) ? new QuantityDef.InView(group) : null;
        }

        var grammar = Grammar.Engine.Start(card);
        return grammar.Read<QuantityDef>(NodeKind.Quantity, new Phrase(words, card)) is { CanReadForPlayer: true } quantity
            && grammar.Render(NodeKind.Quantity, quantity) == words ? quantity : null;
    }

    private static bool LiveCanRead(Quantity quantity) => Effects.LiveDefinition.NeedsNoSource(quantity);
}
