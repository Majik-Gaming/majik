using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 722 — the first station cards that are played whole. Every printed line of each card is checked in a real game at
/// two and four seats: the ability its entry makes, what it has under each symbol at one counter below the number and at
/// it, the creature it becomes, and the station that gets it there.
/// </summary>
[OwnCardRows("every line of a station card at two and four seats: the payer one short, then at its number")]
public sealed class StationCardsInAGameTests
{
    /// <summary>One card: the number its creature symbol prints, its box, the keywords it has from there, and what its
    /// entry draws or makes.</summary>
    public sealed record Ship(string Name, int Creature, int Power, int Toughness, string[] Keywords,
        int Draws = 0, int Tokens = 0, string? Token = null, int TokenPower = 0);

    private static readonly Ship[] Ships =
    [
        new("Borg Scout Sphere", 6, 5, 5, ["Flying"], Draws: 1),
        new("Class-4 Tactical Cube", 7, 4, 4, ["Flying"], Tokens: 2, Token: "Borg Token", TokenPower: 1),
        new("Class-F Shuttlecraft", 6, 2, 4, ["Flying", "Vigilance"]),
        new("Galvanizing Sawship", 3, 6, 5, ["Flying", "Haste"]),
        new("I.K.S. Negh'Var, Imperial Flagship", 10, 6, 6, ["Flying", "Vigilance"]),
        new("Lumen-Class Frigate", 12, 3, 5, ["Flying", "Lifelink"]),
        new("Suurok-Class Science Vessel", 5, 3, 2, ["Flying"], Draws: 1),
        new("U.S.S. Cerritos, Following Up", 6, 4, 4, ["Flying"], Tokens: 2, Token: "Officer Token", TokenPower: 1),
        new("Wedgelight Rammer", 9, 3, 4, ["Flying", "First strike"], Tokens: 1, Token: "Robot Token", TokenPower: 2),
        new("U.S.S. Defiant, Tough Little Ship", 5, 7, 4, ["Flying", "Hexproof"]),
        new("U.S.S. Excelsior, Cutting Edge", 8, 4, 4, ["Flying"]),
        new("Rescue Skiff", 10, 5, 6, ["Flying"]),
    ];

    public static TheoryData<string, int> Cases()
    {
        var data = new TheoryData<string, int>();
        foreach (var ship in Ships)
        {
            data.Add(ship.Name, 2);
            data.Add(ship.Name, 4);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Validates("Class-4 Tactical Cube", 4)]
    [Validates("U.S.S. Defiant, Tough Little Ship", 3)]
    public async Task Rule722_2_EveryPrintedLineOfAStationCardIsPlayed(string name, int seats)
    {
        var expected = Ships.Single(s => s.Name == name);
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"]), carol: extra, dave: extra);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Players.Skip(1).Select(p => (Permanent)game.Place(p, "Grizzly Bears")).ToList();
        var hand = game.Alice.Zones.Hand.GetCards().Count();
        // What the two entry abilities that destroy are aimed at.
        var vanguard = (Permanent)game.Place(game.Bob, "Ornithopter");
        var tapped = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        tapped.Tap();

        if (name.Contains("Defiant", StringComparison.Ordinal)) game.Script(game.Alice).QueueTargets([vanguard]);
        if (name.Contains("Excelsior", StringComparison.Ordinal)) game.Script(game.Alice).QueueTargets([tapped]);
        // What Rescue Skiff brings back.
        var lost = game.Place(game.Alice, "Memnite", ZoneType.Graveyard);
        if (name == "Rescue Skiff") game.Script(game.Alice).QueueTargets([lost]);
        var ship = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();

        vanguard.Zone.Should().Be(name.Contains("Defiant", StringComparison.Ordinal) ? ZoneType.Graveyard : ZoneType.Battlefield, name);
        lost.Zone.Should().Be(name == "Rescue Skiff" ? ZoneType.Battlefield : ZoneType.Graveyard, name);
        tapped.Zone.Should().Be(name.Contains("Excelsior", StringComparison.Ordinal) ? ZoneType.Graveyard : ZoneType.Battlefield, name);
        game.Alice.Zones.Hand.GetCards().Count().Should().Be(hand + expected.Draws, name);
        var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.Name == expected.Token).ToList();
        tokens.Should().HaveCount(expected.Tokens, name);
        foreach (var token in tokens) token.GetEffectivePower().Should().Be(expected.TokenPower);
        CardImplementation.RefusalOf(ship).Should().BeNull(name);

        // The only creature that can pay, and the counters that leave the ship one short once it has.
        foreach (var other in game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p != ship && !p.IsTapped)) other.Tap();
        var payer = (Permanent)game.Enter(game.Alice, expected.Creature >= 4 ? "Hill Giant" : "Grizzly Bears");
        var gain = payer.GetEffectivePower() + (name == "Lumen-Class Frigate" ? 1 : 0);
        ship.Counters.Add(CounterType.Charge, expected.Creature - 1 - gain);
        ship.IsEffectivelyCreature().Should().BeFalse(name);
        foreach (var keyword in expected.Keywords) ship.HasEffectiveKeyword(keyword).Should().BeFalse($"{name}: {keyword}");
        var station = ship.Abilities.OfType<ActivatedAbility>().Single(a => !a.ToString()!.Contains("Mana", StringComparison.Ordinal));
        (await game.ActivateAsync(game.Alice, station)).Should().BeTrue(name);
        await game.ResolveAsync();

        ship.Counters.Count(CounterType.Charge).Should().Be(expected.Creature - 1, name);
        ship.IsEffectivelyCreature().Should().BeFalse($"{name}: one counter short");
        ship.Counters.Add(CounterType.Charge, 1);

        ship.IsEffectivelyCreature().Should().BeTrue(name);
        foreach (var keyword in expected.Keywords) ship.HasEffectiveKeyword(keyword).Should().BeTrue($"{name}: {keyword}");
        var (powerBonus, toughnessBonus) = StationSymbolBonuses.For(game, ship, ship);
        ship.GetEffectivePower().Should().Be(expected.Power + powerBonus, name);
        ship.GetEffectiveToughness().Should().Be(expected.Toughness + toughnessBonus, name);
        bear.GetEffectivePower().Should().Be(2 + StationSymbolBonuses.For(game, ship, bear).Power, "a nonartifact creature");
        payer.GetEffectivePower().Should().Be((expected.Creature >= 4 ? 3 : 2) + StationSymbolBonuses.For(game, ship, payer).Power);
        theirs.Should().OnlyContain(p => p.GetEffectivePower() == 2 && !p.HasEffectiveKeyword("Flying"));
        foreach (var token in tokens)
        {
            token.GetEffectivePower().Should().Be(expected.TokenPower + StationSymbolBonuses.For(game, ship, token).Power);
            token.HasEffectiveKeyword("Flying").Should().Be(name == "Borg Scout Sphere", name);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Borg Scout Sphere", 3)]
    public void Rule722_2a_TheGroupLinesOfTheSpacecraftReachTheirGroupsOnly(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var warrior = (Permanent)game.Place(game.Alice, "Elvish Warrior");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var artifact = (Permanent)game.Place(game.Alice, "Ornithopter");
        var enemy = (Permanent)game.Place(game.Bob, "Elvish Warrior");
        var flagship = (Permanent)game.Place(game.Alice, "I.K.S. Negh'Var, Imperial Flagship");

        warrior.HasEffectiveKeyword("Vigilance").Should().BeTrue("the line stands above the station symbol");
        bear.HasEffectiveKeyword("Vigilance").Should().BeFalse();
        enemy.HasEffectiveKeyword("Vigilance").Should().BeFalse();
        flagship.IsEffectivelyCreature().Should().BeFalse();

        var sphere = (Permanent)game.Place(game.Alice, "Borg Scout Sphere");
        var servo = (Permanent)game.Place(game.Alice, "Memnite");
        sphere.Counters.Add(CounterType.Charge, 5);
        servo.HasEffectiveKeyword("Flying").Should().BeFalse("5 of 6");
        sphere.Counters.Add(CounterType.Charge, 1);
        servo.HasEffectiveKeyword("Flying").Should().BeTrue();
        artifact.HasEffectiveKeyword("Flying").Should().BeTrue();
        bear.HasEffectiveKeyword("Flying").Should().BeFalse("not an artifact creature");

        var frigate = (Permanent)game.Place(game.Alice, "Lumen-Class Frigate");
        frigate.Counters.Add(CounterType.Charge, 1);
        bear.GetEffectivePower().Should().Be(2);
        frigate.Counters.Add(CounterType.Charge, 1);
        bear.GetEffectivePower().Should().Be(3, "2+ is on long before 12+");
        frigate.IsEffectivelyCreature().Should().BeFalse();
    }
}
