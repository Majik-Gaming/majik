using Majik.Core.CardData.Defined.Generated;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ExileTargetThenByTypeSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(TriggeredLineFamily.FamilyName, "operand/graveyard card", "card types before exile", ReadTime.Resolve),
            KlothysGodOfDestiny.CardName,
            "family:triggered(watched-event;At the beginning of your first main phase^ exile target card from a graveyard. If it was a land card^ add {R} or {G}. Otherwise^ you gain 2 life and ~ deals 2 damage to each opponent.)",
            "ability[2].Effect", ((TriggeredAbilityDef)KlothysGodOfDestiny.Definition.Faces[0].Abilities[2]).Effect,
            typeof(DevotionGodsInAGameTests), nameof(DevotionGodsInAGameTests.KlothysReadsTheOriginalCardAndChecksThatItsTargetIsLegal),
            [4, true, false], ["Great Furnace"]),
    ];
}
