using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>When a creature's own state, target or combat line is looked at, and by whom, at a table of four.</summary>
public sealed class SacrificeOwnSourceTimingTests
{
    /// <summary>CR 603.8 — the state is looked at after everything has entered, so only the fish without an Island is sacrificed.</summary>
    [Fact]
    public async Task AnIslandThatEntersWithTheFishKeepsIt()
    {
        using var game = Four();
        var island = game.Place(game.Alice, "Island", ZoneType.Graveyard);
        var dandan = game.Place(game.Alice, "Dandân", ZoneType.Graveyard);
        var lone = game.Place(game.Bob, "Dandân", ZoneType.Graveyard);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(dandan, ZoneType.Battlefield, game.Alice), new(island, ZoneType.Battlefield, game.Alice), new(lone, ZoneType.Battlefield, game.Bob)]);
        Assert.Single(game.Services.Triggers.QueuedSince(0));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, dandan.Zone);
        Assert.Equal(ZoneType.Graveyard, lone.Zone);
    }

    /// <summary>CR 603.8, 109.5 — "you control no Swamps" is asked of whoever controls the creature now.</summary>
    [Fact]
    public async Task AStolenSerpentAsksItsNewController()
    {
        using var game = Four();
        game.Place(game.Alice, "Swamp");
        var serpent = (Permanent)game.Place(game.Alice, "Bog Serpent");
        var sac = game.Record<PermanentSacrificedEvent>();
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Act of Treason", "2R", serpent);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, serpent.Zone);
        Assert.Contains(serpent, game.Alice.Zones.Graveyard.GetCards());
        Assert.Single(sac);
    }

    /// <summary>CR 702.26d, 603.8 — a phased-out Island isn't controlled; a fish that phases with it sees nothing.</summary>
    [Fact]
    public async Task PhasingOutTheLastIslandIsSeen()
    {
        using var game = Four();
        var island = (Permanent)game.Place(game.Alice, "Island");
        var fish = (Permanent)game.Place(game.Alice, "Dandân");
        using (game.Game.EnterScope()) PhaseGroups.Apply([fish, island], []);
        Assert.Empty(game.Services.Triggers.QueuedSince(0));
        using (game.Game.EnterScope()) PhaseGroups.Apply([], [fish, island]);
        Assert.Empty(game.Services.Triggers.QueuedSince(0));
        await ScenarioKit.Cast(game, game.Bob, "Reality Ripple", "1U", island);
        await game.ResolveAsync();
        Assert.True(island.IsPhasedOut);
        Assert.Equal(ZoneType.Graveyard, fish.Zone);
    }

    /// <summary>CR 603.3b — one event sets off the state triggers of two players.</summary>
    [Fact]
    public async Task EveryPlayersStateTriggersGoOnTheStackInTurnOrder()
    {
        using var game = Four();
        foreach (var p in new[] { game.Alice, game.Bob }) game.Place(p, "Island");
        var a1 = game.Place(game.Alice, "Dandân");
        var a2 = game.Place(game.Alice, "Sea Serpent");
        var b = game.Place(game.Bob, "Dandân");
        game.SetTurn(game.Bob);
        var added = game.Record<StackObjectAddedEvent>();
        await ScenarioKit.Cast(game, game.Bob, "Armageddon", "3W");
        await game.ResolveAsync();
        var order = added.Select(x => x.StackObject).OfType<TriggeredAbility>().Select(t => t.Controller).ToArray();
        Assert.Equal([game.Bob, game.Alice, game.Alice], order);
        Assert.All([a1, a2, b], c => Assert.Equal(ZoneType.Graveyard, c.Zone));
    }

    /// <summary>CR 603.8 — a source that leaves with the last other creature has no state to look at.</summary>
    [Fact]
    public async Task AWrathThatTakesItsSourceTriggersNothing()
    {
        using var game = Four();
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Emperor Crocodile");
        var added = game.Record<StackObjectAddedEvent>();
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Wrath of God", "2WW");
        await game.ResolveAsync();
        Assert.Empty(added.Select(x => x.StackObject).OfType<TriggeredAbility>());
    }

    /// <summary>CR 400.7, 603.8 — a firing of the old object doesn't hold back the new one's, and doesn't touch it.</summary>
    [Fact]
    public async Task AReturnedSourceIsNotHeldBackByItsOldFiring()
    {
        using var game = Four();
        var fish = game.Place(game.Alice, "Dandân");
        game.Services.Triggers.EvaluateStateChangeTriggers();
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        game.Leave(fish, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, fish);
        var added = game.Record<StackObjectAddedEvent>();
        var sac = game.Record<PermanentSacrificedEvent>();
        await game.ResolveAsync();
        Assert.Single(added.Select(x => x.StackObject).OfType<TriggeredAbility>());
        Assert.Single(sac);
        Assert.Equal(ZoneType.Graveyard, fish.Zone);
    }

    /// <summary>CR 611.3a, 603.8.</summary>
    [Fact]
    public async Task AStaticThatTakesTheLandTypeAwayIsSeen()
    {
        using var game = Four();
        game.Place(game.Alice, "Volcanic Island");
        var fish = game.Place(game.Alice, "Dandân");
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Blood Moon", "2R");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, fish.Zone);
    }

    /// <summary>CR 115.7, 603.2 — a copy whose target is changed to it makes it become the target.</summary>
    [Fact]
    public async Task ACopyGivenItAsANewTargetTriggers()
    {
        using var game = Four();
        var bear = game.Place(game.Alice, "Phantasmal Bear");
        var other = game.Place(game.Alice, "Colossal Dreadmaw");
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", other);
        var spell = game.Services.Stack.GetAll().Single();
        var copier = game.Place(game.Carol, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Carol, "RR");
        game.Script(game.Carol).QueueTargets([spell]);
        game.Script(game.Carol).QueueTargets([bear]);
        var sac = game.Record<PermanentSacrificedEvent>();
        Assert.True(await game.CastAsync(game.Carol, copier));
        await game.ResolveAsync();
        Assert.Contains(sac, s => s.SacrificedCard == bear);
    }

    /// <summary>CR 303.4a, 603.2.</summary>
    [Fact]
    public async Task AnAuraSpellTargetsItsBearerButNotAnAuraItAlreadyHas()
    {
        using var game = Four();
        var bear = game.Place(game.Alice, "Phantasmal Bear");
        game.SetTurn(game.Bob);
        var aura = await ScenarioKit.Cast(game, game.Bob, "Pacifism", "1W", bear);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        var armor = await ScenarioKit.Cast(game, game.Alice, "Illusionary Armor", "4U", host);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, armor.Zone);
        Assert.Equal(6, host.GetEffectivePower());
        var second = await ScenarioKit.Cast(game, game.Alice, "Spectral Prison", "1U", host);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, armor.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
    }

    /// <summary>CR 400.7, 511.2.</summary>
    [Fact]
    public async Task AnAttackerThatLeavesAndReturnsIsNotSacrificedAtEndOfCombat()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library), bob: new TestSeat(Deck: ScenarioKit.Library));
        var fog = (Permanent)game.Place(game.Alice, "Fog Elemental");
        fog.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(fog, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Leave(fog, ZoneType.Exile);
            game.MoveOntoBattlefield(game.Alice, fog);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Battlefield, fog.Zone);
    }

    /// <summary>CR 603.3b — the trigger waits beside landfall for its controller's order; a land that is put in isn't played (CR 305.4).</summary>
    [Fact]
    public async Task PlayingASecondCitySacrificesOnlyTheFirst()
    {
        using var game = Four();
        game.SetTurn(game.Alice);
        var city = game.Place(game.Alice, "City of Traitors");
        game.Place(game.Alice, "Lotus Cobra");
        var second = game.Place(game.Alice, "City of Traitors", ZoneType.Hand);
        var added = game.Record<StackObjectAddedEvent>();
        var ordered = 0;
        game.Script(game.Alice).QueueTriggerOrder(items => { ordered = items.Count; return items; });
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(second)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, city.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
        Assert.Equal(2, ordered);
        Assert.Equal(2, added.Count);
        var put = game.Place(game.Alice, "Forest", ZoneType.Hand);
        await game.EnterAsync(game.Alice, put);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, second.Zone);
    }

    /// <summary>CR 305.1.</summary>
    [Fact]
    public async Task ALandPlayedFromTheGraveyardIsPlayed()
    {
        using var game = Four();
        game.SetTurn(game.Alice);
        var city = game.Place(game.Alice, "City of Traitors");
        game.Place(game.Alice, "Crucible of Worlds");
        var land = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, city.Zone);
    }

    /// <summary>CR 603.8 — a creature with toughness 3 leaves the Armodon alone; one with toughness 2 doesn't.</summary>
    [Fact]
    public async Task TheArmodonTellsToughnessTwoFromThree()
    {
        using var game = Four();
        var armodon = game.Place(game.Alice, "Endangered Armodon");
        game.Place(game.Alice, "Hill Giant");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, armodon.Zone);
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, armodon.Zone);
    }

    private static TestGame Four() => new(carol: new(), dave: new());
}
