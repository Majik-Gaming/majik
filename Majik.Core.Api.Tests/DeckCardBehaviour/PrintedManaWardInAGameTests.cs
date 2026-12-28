using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.TestSupport;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class PrintedManaWardInAGameTests
{
    [Theory]
    [InlineData("Aboleth Spawn")]
    [InlineData("Cackling Prowler")]
    public async Task AnOpponentWhoCannotPayHasTheirSpellCountered(string name)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Shock"], Battlefield: ["Mountain"]),
            new Seat(Battlefield: [name]));
        using var facade = table.Facade;
        var warded = table.In(table.Bob, ZoneType.Battlefield, name);
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        table.PreferTargets.Add(warded.InstanceId);
        var counters = new List<SpellCounteredEvent>();
        facade.EventBus.Subscribe<SpellCounteredEvent>(counters.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(shock)));

        Assert.Empty(table.Problems);
        var counter = Assert.Single(counters);
        Assert.Same(shock, counter.CounteredSpell.Card);
        Assert.Equal(SpellCounterReason.CounteredByEffect, counter.Reason);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TolarianTerrorOffersTheCasterExactlyTwoMana(int seats)
    {
        var table = Table(seats, new Seat(Hand: ["Shock"], Battlefield: ["Mountain", "Wastes", "Wastes"]),
            new Seat(Battlefield: ["Tolarian Terror"]));
        using var facade = table.Facade;
        var terror = (Creature)table.In(table.Bob, ZoneType.Battlefield, "Tolarian Terror");
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        table.PreferTargets.Add(terror.InstanceId);
        var damage = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(damage.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(shock)));

        Assert.Empty(table.Problems);
        var prompt = Assert.Single(table.Prompts, p => p.YesNoView?.SourceCardName == terror.Name);
        Assert.Equal(table.Alice.Id, prompt.PlayerId);
        Assert.Contains("pay {2}", prompt.YesNoView!.Question, StringComparison.Ordinal);
        Assert.Equal(2, Assert.Single(damage, e => ReferenceEquals(e.TargetCard, terror)).Amount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MalfunctioningHolodeckWardsWhileItIsJustAnArtifact(int seats)
    {
        var table = Table(seats, new Seat(Hand: ["Disenchant"], Battlefield: ["Plains", "Wastes"]),
            new Seat(Battlefield: ["Malfunctioning Holodeck"]));
        using var facade = table.Facade;
        var holodeck = table.In(table.Bob, ZoneType.Battlefield, "Malfunctioning Holodeck");
        var disenchant = table.In(table.Alice, ZoneType.Hand, "Disenchant");
        table.PreferTargets.Add(holodeck.InstanceId);
        var countered = new List<SpellCounteredEvent>();
        facade.EventBus.Subscribe<SpellCounteredEvent>(countered.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(disenchant)));

        Assert.Empty(table.Problems);
        Assert.Same(disenchant, Assert.Single(countered).CounteredSpell.Card);
        Assert.True(((Permanent)holodeck).IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PatchworkAutomatonGetsOneCounterPerArtifactSpellItsControllerCasts(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var automaton = (Permanent)game.Place(game.Alice, "Patchwork Automaton");
        var artifact = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var otherArtifact = game.Place(game.Bob, "Memnite", ZoneType.Hand);
        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{1}{G}");

        Assert.True(await game.CastAsync(game.Alice, artifact));
        await game.ResolveAsync();
        Assert.Equal(1, automaton.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(await game.CastAsync(game.Alice, creature));
        await game.ResolveAsync();
        game.SetTurn(game.Bob);
        Assert.True(await game.CastAsync(game.Bob, otherArtifact));
        await game.ResolveAsync();
        Assert.Equal(1, automaton.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static LiveTable Table(int seats, Seat alice, Seat bob) =>
        seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
}
