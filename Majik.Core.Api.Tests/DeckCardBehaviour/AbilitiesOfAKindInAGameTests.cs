using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 109.2, 106.4: "activate abilities of &lt;kind&gt;" names abilities of
/// permanents of that kind, so the mana pays no ability of a card in a hand or a
/// graveyard. "Abilities of &lt;kind&gt; sources" names the source wherever it is.
/// Real games through <see cref="GameFacade"/>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class AbilitiesOfAKindInAGameTests(ITestOutputHelper output)
{
    // Power Depot's {C} is unrestricted; its coloured mana pays only artifact
    // spells and abilities of artifacts. Oaken Siren's {U} pays abilities of
    // artifact sources.
    [Theory]
    [InlineData("Power Depot", ZoneType.Hand, "Glassdust Hulk", false)]
    [InlineData("Power Depot", ZoneType.Graveyard, "Combat Courier", false)]
    [InlineData("Oaken Siren", ZoneType.Hand, "Glassdust Hulk", true)]
    [InlineData("Oaken Siren", ZoneType.Graveyard, "Combat Courier", true)]
    public async Task AbilityOfACardOutsideTheBattlefield_IsPaidOnlyByManaForSources(
        string mana, ZoneType zone, string cardName, bool pays)
    {
        var (t, card) = Table(mana, zone, cardName);
        var ability = card.Abilities.OfType<ActivatedAbility>().Single(a => ActivationZone.WorksFrom(a, zone));
        bool? offered = null;
        var sent = false;

        await t.RunAsync(p =>
        {
            if (sent || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            sent = true;
            offered = IsOffered(p, card);
            return new ActivateAbilityCommand(card.InstanceId, ability.Id);
        }, maxTurns: 1);
        foreach (var problem in t.Problems) output.WriteLine(problem);

        offered.Should().Be(pays, $"{mana}'s mana may {(pays ? "" : "not ")}be spent on {cardName} in the {zone}");
        if (pays)
        {
            card.Zone.Should().NotBe(zone, "the ability was activated and paid");
            Source(t, mana).IsTapped.Should().BeTrue();
        }
        else
        {
            card.Zone.Should().Be(zone, "a refused activation changes nothing");
            Source(t, mana).IsTapped.Should().BeFalse();
        }
    }

    // The same, with the mana already in the pool when the ability is chosen.
    [Theory]
    [InlineData(ZoneType.Hand, "Glassdust Hulk", "U")]
    [InlineData(ZoneType.Graveyard, "Combat Courier", "U")]
    public async Task FloatingManaForAbilitiesOfAKind_DoesNotPayAnAbilityOutsideTheBattlefield(
        ZoneType zone, string cardName, string color)
    {
        var (t, card) = Table("Power Depot", zone, cardName);
        var depot = Source(t, "Power Depot");
        var ability = card.Abilities.OfType<ActivatedAbility>().Single(a => ActivationZone.WorksFrom(a, zone));
        bool? offered = null;
        var step = 0;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            switch (step++)
            {
                case 0: return new ActivateManaAbilityCommand(depot.InstanceId, color);
                case 1:
                    offered = IsOffered(p, card);
                    return new ActivateAbilityCommand(card.InstanceId, ability.Id);
                default: return null;
            }
        }, maxTurns: 1);

        offered.Should().BeFalse();
        card.Zone.Should().Be(zone);
    }

    // CR 601.2h: an ability whose cost sacrifices its source is paid with mana
    // for abilities of its kind, whether that mana is made before or during the
    // activation.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SacrificingItsOwnSource_IsStillAnAbilityOfAPermanent(bool floatFirst)
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Mind Stone", "Soldevi Machinist"], Library: ["Island", "Island", "Island"]),
            new Seat());
        var stone = t.In(t.Alice, ZoneType.Battlefield, "Mind Stone");
        var machinist = Source(t, "Soldevi Machinist");
        var ability = stone.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        bool? offered = null;
        var step = floatFirst ? 0 : 1;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            switch (step++)
            {
                case 0: return new ActivateManaAbilityCommand(machinist.InstanceId, "C");
                case 1:
                    offered = IsOffered(p, stone);
                    return new ActivateAbilityCommand(stone.InstanceId, ability.Id);
                default: return null;
            }
        }, maxTurns: 1);
        foreach (var problem in t.Problems) output.WriteLine(problem);

        offered.Should().BeTrue();
        stone.Zone.Should().Be(ZoneType.Graveyard, "it was sacrificed as a cost");
        machinist.IsTapped.Should().BeTrue("its mana paid {1}");
    }

    private static (LiveTable T, ICard Card) Table(string mana, ZoneType zone, string cardName)
    {
        var t = LiveTable.Create(
            new Seat(
                Hand: zone == ZoneType.Hand ? [cardName] : null,
                Graveyard: zone == ZoneType.Graveyard ? [cardName] : null,
                Battlefield: [mana],
                Library: ["Island", "Island", "Island"]),
            new Seat());
        return (t, t.In(t.Alice, zone, cardName));
    }

    private static Permanent Source(LiveTable t, string name) =>
        (Permanent)t.In(t.Alice, ZoneType.Battlefield, name);

    private static bool? IsOffered(PromptDto p, ICard card) =>
        p.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == card.InstanceId && a.Kind != "Mana");
}
