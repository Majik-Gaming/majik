using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.CardData;

/// <summary>Materializes whole printed self-reduction paragraphs on the fallback build route.</summary>
public static class AffinityBinder
{
    public static bool Bind(ICard card, CardEntity entity)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(entity);
        if (card is not Card concrete || entity.OracleText is not { } text) return false;

        var bound = false;
        var paragraphs = text.Split('\n');
        for (var i = 0; i < paragraphs.Length; ++i)
        {
            var line = paragraphs[i].Trim();
            if (CostModifierFamily.ReadSpellReduction(line) is not { } frame) continue;
            var source = new FaceParagraph(i + 1, line);
            CostModifierFamily.Materialize(concrete, frame with { SourceParagraph = source });
            bound = true;
        }
        return bound;
    }
}
