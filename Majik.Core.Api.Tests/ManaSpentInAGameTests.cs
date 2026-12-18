using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Majik-Gaming/majik#5665 step 1, shared with #5555 — CR 118.10, 601.2h: the
/// mana spent to cast a spell is one record, built from what the payment
/// spent, on the spell and on the permanent it becomes. It is mana only: life
/// paid for Phyrexian mana (CR 107.4f) is not in it.
/// </summary>
public sealed class ManaSpentInAGameTests
{
    private static Spell OnTheStack(TestGame game, ICard card) =>
        game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card).Subject;

    // CR 107.4f: two Phyrexian symbols paid with 4 life spend 1 mana, not the
    // cost's mana value of 3.
    [Fact]
    public async Task APhyrexianCostPaidWithLife_SpendsOnlyTheMana()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var dismember = game.Place(game.Alice, "Dismember", ZoneType.Hand);
        game.AddMana(game.Alice, "1");

        (await game.CastAsync(game.Alice, dismember, target)).Should().BeTrue();

        var spell = OnTheStack(game, dismember);
        game.Alice.LifeTotal.Should().Be(16, "both {B/P} symbols were paid with 2 life each (CR 107.4f)");
        spell.ManaSpent.Total.Should().Be(1);
        spell.TotalManaSpentThisCast.Should().Be(1);
        dismember.TotalManaSpentThisCast.Should().Be(1);
        spell.WasFreeCast.Should().BeFalse("one mana was spent");
    }

    // CR 118.10, 601.2h: the record is the units spent, so it knows their colours.
    [Fact]
    public async Task TheRecordHoldsTheUnitsSpent_AndTheirColours()
    {
        using var game = new TestGame();
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.AddMana(game.Alice, "2RR");

        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();

        var spent = OnTheStack(game, giant).ManaSpent;
        spent.Total.Should().Be(4);
        spent.OfColor(ManaColor.Red).Should().Be(2);
        spent.OfColor(ManaColor.Colorless).Should().Be(2);
        spent.DistinctColors.Should().Equal(ManaColor.Red);
        spent.Snow.Should().Be(0);
    }

    // CR 601.2f, 601.2h: the mana spent is what the reduced cost took.
    [Fact]
    public async Task ACostReduction_LowersTheManaSpent()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Ruby Medallion");
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");

        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();

        OnTheStack(game, giant).ManaSpent.Total.Should().Be(3, "{3}{R} less {1}");
    }

    // CR 601.2f, 601.2h: and a cost increase raises it.
    [Fact]
    public async Task ACostIncrease_RaisesTheManaSpent()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Sphere of Resistance");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "1R");

        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();

        OnTheStack(game, bolt).ManaSpent.Total.Should().Be(2, "{R} plus {1} for every spell");
    }

    // CR 107.3, 601.2b: each {X} in the cost is paid with X mana.
    [Fact]
    public async Task AnXSpell_SpendsXForEachXInTheCost()
    {
        using var game = new TestGame();
        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        game.AddMana(game.Alice, "4");
        game.Script(game.Alice).QueueX(2);

        (await game.CastAsync(game.Alice, ballista)).Should().BeTrue();

        OnTheStack(game, ballista).ManaSpent.Total.Should().Be(4, "{X}{X} with X = 2");
    }

    // CR 601.2b, 601.2h: the mana of an additional cost is spent with the rest.
    [Fact]
    public async Task AKickerPaidInMana_IsPartOfTheManaSpent()
    {
        using var game = new TestGame();
        var bushwhacker = game.Place(game.Alice, "Goblin Bushwhacker", ZoneType.Hand);
        game.AddMana(game.Alice, "RR");

        (await game.ActAsync(game.Alice, new Majik.Core.Players.Agents.PriorityAction.CastSpell(
            bushwhacker, [],
            AdditionalCosts: [new Majik.Core.Costs.KickerAdditionalCost(bushwhacker, ManaCost.Parse("{R}"))])))
            .Should().BeTrue();

        var spell = OnTheStack(game, bushwhacker);
        spell.WasKicked.Should().BeTrue();
        spell.ManaSpent.Total.Should().Be(2, "{R} and the kicker {R}");
    }

    // CR 702.66: exiled cards pay for generic mana but are not mana.
    [Fact]
    public async Task Delve_PaysWithCards_NotMana()
    {
        using var game = new TestGame();
        var angler = game.Place(game.Alice, "Gurmag Angler", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "3B");
        game.Script(game.Alice).QueueChoice(options => options.Take(3).ToList());

        (await game.CastAsync(game.Alice, angler)).Should().BeTrue();

        var spell = OnTheStack(game, angler);
        game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty("three cards were exiled for {3}");
        spell.ManaSpent.Total.Should().Be(4, "{6}{B} less three exiled cards");
    }

    // CR 118.9a, 118.10: a spell that costs {0} spends no mana.
    [Fact]
    public async Task ACostOfZero_SpendsNothing_AndIsAFreeCast()
    {
        using var game = new TestGame();
        var ornithopter = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);

        (await game.CastAsync(game.Alice, ornithopter)).Should().BeTrue();

        var spell = OnTheStack(game, ornithopter);
        spell.ManaSpent.Should().BeSameAs(ManaSpent.None);
        spell.WasFreeCast.Should().BeTrue();
        spell.TotalManaSpentThisCast.Should().Be(0);
    }

    // CR 707.10: a copy of a spell is not cast, so it has no mana spent; the
    // spell that was copied keeps its own.
    [Fact]
    public async Task ACopyOfASpell_HasNoManaSpent()
    {
        using var game = new TestGame();
        var targeted = game.Record<Majik.Core.Domain.DomainEvents.TargetsChosenEvent>();
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var twincast = game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        var original = OnTheStack(game, bolt);
        game.AddMana(game.Alice, "UU");
        game.Script(game.Alice).QueueTargets([original]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.CastAsync(game.Alice, twincast)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(14, "the Bolt and its copy each dealt 3");
        var copy = targeted.Select(e => e.StackObject).OfType<Spell>().Should().ContainSingle(s => s.IsCopy).Subject;
        copy.ManaSpent.Should().BeSameAs(ManaSpent.None);
        original.ManaSpent.Total.Should().Be(1, "the original's record is its own, untouched");
    }

    // CR 400.7d: the permanent a spell becomes knows how it was cast; it is a
    // new object when it changes zone.
    [Fact]
    public async Task ThePermanentKeepsTheRecord_UntilItChangesZone()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.ManaSpent.Total.Should().Be(2);
        bears.ManaSpent.OfColor(ManaColor.Green).Should().Be(1);

        game.Leave(bears, ZoneType.Graveyard);

        bears.ManaSpent.Should().BeSameAs(ManaSpent.None);
        bears.TotalManaSpentThisCast.Should().Be(0);
    }

    // A card that was never cast (placed, put onto the battlefield) has none.
    [Fact]
    public void ACardNeverCast_HasNoManaSpent()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears");
        bears.ManaSpent.Should().BeSameAs(ManaSpent.None);
    }
}
