using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedCyclingTests
{
    [Theory]
    [InlineData("missing", "no installed cycling ability")]
    [InlineData("price", "price differs")]
    [InlineData("zone", "permission, timing or targeting differs")]
    [InlineData("tag", "discard its source as a cycling cost")]
    [InlineData("draw", "must draw one card")]
    [InlineData("duplicate", "unmatched cycling installation")]
    public void ACorrectFrameLabelCannotConcealADifferentInstallation(string changed, string message)
    {
        const string name = "Barkhide Mauler";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        NamedDeckBuild.Visit([row], (_, canonical, built, _) =>
        {
            var card = Assert.IsAssignableFrom<Majik.Core.Cards.Card>(built);
            var record = CardRecords.All[canonical.Name];
            var abilities = card.AbilitiesOfEveryFace;
            var live = abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
            ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>()).Problems.Should().BeEmpty();

            var changedAbility = new ActivatedAbility(card, card.Owner!,
                costs:
                [
                    changed == "price" ? new ManaCostCost("{1}") : live.Costs[0],
                    changed == "tag" ? new DiscardSelfCost(card) : live.Costs[1],
                ],
                effects: changed == "draw"
                    ? [new ActivatedAbilityDef.BoundEffect(new EffectDef.Draw(QuantityDef.Of(2)), card, "Cycling {2}")]
                    : live.Effects)
            {
                ActivatedFrom = changed == "zone" ? ZoneType.Battlefield : live.ActivatedFrom,
                Definition = live.Definition,
                KeywordName = ZoneKeywords.Cycling,
                Label = live.Label,
            };

            var installed = changed == "duplicate" ? abilities.Append(changedAbility).ToArray()
                : abilities.Where(ability => !ReferenceEquals(ability, live))
                    .Concat(changed == "missing" ? [] : new IAbility[] { changedAbility }).ToArray();
            ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>(), abilities: installed)
                .Problems.Should().Contain(problem => problem.Contains(message, StringComparison.Ordinal));
        });
    }
}
