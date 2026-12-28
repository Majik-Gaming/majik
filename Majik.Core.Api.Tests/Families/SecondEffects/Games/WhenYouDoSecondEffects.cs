using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class WhenYouDoSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games
    {
        get
        {
            const string name = "Seven of Nine, Tertiary Adjunct";
            var record = EmbeddedCardRepository.Shared.GetByName(name)!;
            var family = new ActivatedLootFamily();
            var reading = family.Read(record, PrintedLines.Of(record).Single(line => line.Number == 1))!;
            var frame = (ActivatedAbilityDef)family.Define(reading)!.Value.Single();
            var action = ((EffectDef.Sequence)frame.Effect).Steps[1];
            yield return new(new("activated-loot", "operand/discard result", "zone replacement", ReadTime.Resolve),
                name, family.Cite(reading), "ability[0].Effect.Steps[1]", action,
                typeof(DiscardReflexiveInAGameTests), nameof(DiscardReflexiveInAGameTests.AGraveyardReplacementStillLetsSevenOfNineTrigger),
                [4], ["Rest in Peace", "Sol Ring"]);
        }
    }
}
