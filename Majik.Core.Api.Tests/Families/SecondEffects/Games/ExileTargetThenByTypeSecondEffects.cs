using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ExileTargetThenByTypeSecondEffects : ISecondEffectGames
{
    private const string CardName = "Klothys, God of Destiny";
    private static readonly EffectDef Branch = RequiredCard.Definition(CardName)
        .Faces[0].Abilities.OfType<TriggeredAbilityDef>().Single().Effect;

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(TriggeredLineFamily.FamilyName, "operand/graveyard card", "card types before exile", ReadTime.Resolve),
            CardName,
            "family:triggered(watched-event;At the beginning of your first main phase^ exile target card from a graveyard. If it was a land card^ add {R} or {G}. Otherwise^ you gain 2 life and ~ deals 2 damage to each opponent.)",
            "ability[0].Effect", Branch,
            typeof(DevotionGodsInAGameTests), nameof(DevotionGodsInAGameTests.KlothysReadsTheOriginalCard),
            [4, true], ["Great Furnace"]),
    ];
}
