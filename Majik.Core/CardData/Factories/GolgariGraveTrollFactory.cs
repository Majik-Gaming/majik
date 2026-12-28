using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>The legacy shell for Golgari Grave-Troll. Its own entry replacement is read from the printed line
/// (CR 614.1c, 614.12), and Dredge 6 uses the shared draw replacement (CR 702.52).</summary>
[CardName("Golgari Grave-Troll")]
public static class GolgariGraveTrollFactory
{
    public const string CardName = "Golgari Grave-Troll";
    public const string PrintedManaCost = "{3}{B}{G}";
    public const int BasePower = 0;
    public const int BaseToughness = 0;
    public const int DredgeValue = 6;

    public static Creature Create(Player owner) => Build(owner, null);

    public static Creature Create(CardBuildContext context)
    {
        var replacements = context.Services.Replacements;
        var card = Build(context.Owner, replacements);
        if (context.Entity is { } entity)
            foreach (var line in PrintedLines.Of(entity))
                if (OwnEntryCountersFamily.ReadFrame(entity, line.RecordText) is { } frame)
                    replacements.Register(frame.ReplacementFor(card));
        return card;
    }

    private static Creature Build(Player owner, ReplacementBus? replacements)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var card = new Creature(CardName, PrintedManaCost, BasePower, BaseToughness,
            subtypes: [CardSubtype.Zombie, CardSubtype.Troll]);
        card.SetOwner(owner);
        card.SetController(owner);
        DredgeFactory.Build(card, DredgeValue, replacements);
        return card;
    }
}
