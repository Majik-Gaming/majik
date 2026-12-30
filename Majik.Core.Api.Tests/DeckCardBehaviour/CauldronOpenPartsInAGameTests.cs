using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The part of Agatha's Soul Cauldron that does not work, in real games: line 2,
/// which no test claims, so the card is refused (<see cref="CauldronRefusedInAGameTests"/>).
/// The marker fails once costed mana abilities are granted; claim line 2 again
/// only when its other open parts are fixed too.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("the refused part of another card, and which costed mana abilities it would have to grant")]
public sealed class CauldronOpenPartsInAGameTests
{
    private const string Cauldron = "Agatha's Soul Cauldron";

    // Line 2: a mana ability with a cost beyond {T} is not granted (CR 605.1a, 613.1f).
    [Theory]
    [InlineData("Heritage Druid")]
    [InlineData("Servant of the Conduit")]
    [InlineData("Viridian Acolyte")]
    public async Task ACostedManaAbilityOfAnExiledCreatureCard_IsNotGranted(string exiled)
    {
        var (t, cauldron, giant) = Table(exiled);

        await Exile(t, cauldron, t.In(t.Alice, ZoneType.Graveyard, exiled), giant);

        giant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        ExpectedFailure.Because(5764, () => giant.EffectiveAbilities.OfType<IManaAbility>().Should().NotBeEmpty(
            $"the Giant has a +1/+1 counter, so it has {exiled}'s mana ability (CR 613.1f)"));
    }

    // Line 3 works: a creature card the Cauldron exiles is heard leaving the graveyard (CR 603.2).
    [Fact]
    public async Task TheExile_IsHeardByALeavesTheGraveyardTrigger()
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: [Cauldron, "Hill Giant", "Dredger's Insight"], Graveyard: ["Grizzly Bears"]),
            new Seat());
        var cauldron = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Cauldron);
        var giant = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Hill Giant");
        var bears = t.In(t.Alice, ZoneType.Graveyard, "Grizzly Bears");
        var life = t.Alice.LifeTotal;

        await Exile(t, cauldron, bears, giant);

        bears.Zone.Should().Be(ZoneType.Exile);
        t.Alice.LifeTotal.Should().Be(life + 1,
            "a creature card left the graveyard, so Dredger's Insight gains 1 life");
    }

    private static (LiveTable Table, Permanent Cauldron, Permanent Giant) Table(string exiled)
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: [Cauldron, "Hill Giant"], Graveyard: [exiled]), new Seat());
        return (t, (Permanent)t.In(t.Alice, ZoneType.Battlefield, Cauldron),
            (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Hill Giant"));
    }

    private static async Task Exile(LiveTable t, ICard cauldron, ICard card, ICard bearer)
    {
        t.TargetOrder.Enqueue(card.InstanceId);
        t.TargetOrder.Enqueue(bearer.InstanceId);
        var ability = cauldron.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility);
        await t.RunAsync(t.InMain(() => new ActivateAbilityCommand(cauldron.InstanceId, ability.Id)));
        t.Problems.Should().BeEmpty();
    }
}
