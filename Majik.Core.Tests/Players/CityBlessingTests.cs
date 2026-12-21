using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Players;

public sealed class CityBlessingTests
{
    [Fact]
    public void TenPermanentsWithoutAscendDoNotGiveTheBlessing()
    {
        using var game = new TestGame();
        var events = game.Record<GainedCitysBlessingEvent>();
        for (var i = 0; i < 10; i++) game.Place(game.Alice, "Forest");
        game.Alice.HasCitysBlessing.Should().BeFalse();
        events.Should().BeEmpty();
    }

    [Fact]
    public void AnAscendPermanentAndNinePermanentsDoNotQualify()
    {
        using var game = new TestGame(carol: new());
        var source = new Creature("Ascend witness", "{1}", 1, 1);
        source.AddAbility(new KeywordAbility(AscendRules.Keyword, source, game.Alice));
        game.Place(game.Alice, source);
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Forest");
        game.Place(game.Carol, "Forest");
        game.Alice.HasCitysBlessing.Should().BeFalse();
        game.Bob.HasCitysBlessing.Should().BeFalse();
        game.Carol.HasCitysBlessing.Should().BeFalse();
    }

    [Fact]
    public void AGrantOnTheBattlefieldQualifiesImmediatelyAndOnlyOnce()
    {
        using var game = new TestGame();
        var events = game.Record<GainedCitysBlessingEvent>();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        for (var i = 0; i < 9; i++) game.Place(game.Alice, "Forest");
        var grant = AbilityEffects.GrantUntilEndOfTurn(land, AscendRules.Keyword);
        game.Services.Effects.Register(grant);
        game.Alice.HasCitysBlessing.Should().BeTrue();
        Assert.Same(game.Alice, Assert.Single(events).Player);
        game.Services.Stack.IsEmpty.Should().BeTrue();

        game.Services.Effects.Unregister(grant);
        game.Leave(land, ZoneType.Exile);
        game.Alice.Zones.Battlefield.Count.Should().Be(9);
        game.Alice.HasCitysBlessing.Should().BeTrue();
        events.Should().ContainSingle();
    }

    [Fact]
    public async Task OneSimultaneousEntryAndDepartureDoNotCreateATenthPermanent()
    {
        using var game = new TestGame();
        var source = new Creature("Ascend witness", "{1}", 1, 1);
        source.AddAbility(new KeywordAbility(AscendRules.Keyword, source, game.Alice));
        game.Place(game.Alice, source);
        var departing = game.Place(game.Alice, "Forest");
        for (var i = 0; i < 7; i++) game.Place(game.Alice, "Forest");
        var incoming = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var events = game.Record<GainedCitysBlessingEvent>();
        await game.Services.Zones.MoveCardsToAsync(
            [new ZoneMove(incoming, ZoneType.Battlefield), new ZoneMove(departing, ZoneType.Graveyard)],
            new ResolutionContext(game.Alice, null, game.Context(game.Alice), []));
        game.Alice.Zones.Battlefield.Count.Should().Be(9);
        Assert.False(game.Alice.HasCitysBlessing);
        Assert.Empty(events);
    }

    [Fact]
    public async Task AZeroToughnessTenthPermanentQualifiesBeforeStateBasedActions()
    {
        using var game = new TestGame();
        var source = new Creature("Ascend witness", "{1}", 1, 1);
        source.AddAbility(new KeywordAbility(AscendRules.Keyword, source, game.Alice));
        game.Place(game.Alice, source);
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Forest");
        var tenth = new Creature("Temporary tenth permanent", "", 0, 0);
        await game.EnterAsync(game.Alice, tenth);
        Assert.True(game.Alice.HasCitysBlessing);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, tenth.Zone);
        Assert.True(game.Alice.HasCitysBlessing);
    }

    [Fact]
    public void TheForkHasItsOwnBusAndBlessingState()
    {
        using var live = new TestGame();
        var source = new Creature("Ascend witness", "{1}", 1, 1);
        source.AddAbility(new KeywordAbility(AscendRules.Keyword, source, live.Alice));
        live.Place(live.Alice, source);
        for (var i = 0; i < 8; i++) live.Place(live.Alice, "Forest");
        var tenth = live.Place(live.Alice, "Forest", ZoneType.Hand);
        var liveEvents = live.Record<GainedCitysBlessingEvent>();
        var fork = SandboxGame.From(live.Players, new GameRandom(812),
            _ => new ScriptedAgent { PlainAnswers = true }, live.Services.Stack, live.Services.TurnState);
        var forkAlice = fork.State.PlayerFor(live.Alice);
        var forkTenth = fork.State.CopyOf(tenth)!;
        Assert.Same(live.Services.EventBus, live.Alice.AttachedEventBus);
        Assert.Same(fork.Game.Services.EventBus, forkAlice.AttachedEventBus);
        var copyEvents = new List<GainedCitysBlessingEvent>();
        fork.Game.Services.EventBus.Subscribe<GainedCitysBlessingEvent>(copyEvents.Add);

        using (fork.Game.EnterScope())
            fork.Game.Services.Zones.MoveCard(forkTenth, ZoneType.Hand, ZoneType.Battlefield);
        Assert.Same(forkAlice, Assert.Single(copyEvents).Player);
        forkAlice.HasCitysBlessing.Should().BeTrue();
        live.Alice.HasCitysBlessing.Should().BeFalse();
        liveEvents.Should().BeEmpty();
        var child = SandboxGame.From(fork.Game.Players, new GameRandom(812),
            _ => new ScriptedAgent { PlainAnswers = true }, fork.Game.Services.Stack, fork.Game.Services.TurnState);
        child.State.PlayerFor(forkAlice).HasCitysBlessing.Should().BeTrue();
    }
}
