using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class FiremindsResearchInAGameTests
{
    internal const string Research = "Firemind's Research";
    internal const string Doubler = "Vorinclex, Monstrous Raider";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task DoubledPlacementsPayForTheDrawAndTheTargetedDamage(int seats)
    {
        CardPlayability.RefusedIn([Research, Doubler], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        await ScenarioKit.PutReplacement(game, game.Alice, Doubler);
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, Research, "UR");
        await game.ResolveAsync();

        var (draw, damage) = (source.Abilities.OfType<IActivatedAbility>().First(),
            source.Abilities.OfType<IActivatedAbility>().Last());
        var target = game.Place(game.Bob, "Grizzly Bears");
        var additions = game.Record<CounterAddedEvent>();
        game.SetTurn(game.Alice);
        for (var i = 0; i < 4; i++)
        {
            await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
            source.Counters.Count(CounterType.Charge).Should().Be(2 * i);
            await game.ResolveAsync();
            source.Counters.Count(CounterType.Charge).Should().Be(2 * (i + 1));
        }

        additions.Select(added => added.Amount).Should().Equal(2, 2, 2, 2);
        additions.Should().OnlyContain(added => added.Target == source);

        var first = game.Alice.Zones.Library.GetCards().First();
        game.AddMana(game.Alice, "1U");
        (await game.ActivateAsync(game.Alice, draw)).Should().BeTrue();
        source.Counters.Count(CounterType.Charge).Should().Be(6);
        first.Zone.Should().Be(ZoneType.Library);
        await game.ResolveAsync();
        first.Zone.Should().Be(ZoneType.Hand);

        game.AddMana(game.Alice, "1R");
        (await game.ActivateAsync(game.Alice, damage, target)).Should().BeTrue();
        source.Counters.Count(CounterType.Charge).Should().Be(1);
        target.Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 602.1, 118.3, 113.7a, 115.4: at instant speed on another player's turn, five counters from this source alone, and the
    // damage is still dealt by a source that left. The counters stay spent.
    [Theory]
    [InlineData("player", 2)]
    [InlineData("planeswalker", 4)]
    public async Task TheDamageIsActivatedOnAnotherPlayersTurnAndOutlivesItsSource(string kind, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var source = (Permanent)game.Place(game.Alice, Research);
        var other = (Permanent)game.Place(game.Alice, Research);
        var walker = (Permanent)await game.EnterAsync(game.Bob, "Jace, the Mind Sculptor");
        using (game.Game.EnterScope())
        {
            source.Counters.Add(CounterType.Charge, 4);
            other.Counters.Add(CounterType.Charge, 9);
            walker.Counters.Add(CounterType.Loyalty, 4);
        }
        var loyalty = walker.Counters.Count(CounterType.Loyalty);
        var life = game.Bob.LifeTotal;
        var damage = source.Abilities.OfType<IActivatedAbility>().Last();
        object target = kind == "player" ? game.Bob : walker;
        game.SetTurn(game.Bob, StepStateType.Upkeep);

        game.AddMana(game.Alice, "1R");
        (await game.ActivateAsync(game.Alice, damage, target)).Should().BeFalse("four counters do not pay for five");
        source.Counters.Count(CounterType.Charge).Should().Be(4);
        using (game.Game.EnterScope()) source.Counters.Add(CounterType.Charge);
        game.AddMana(game.Bob, "1R");
        (await game.ActivateAsync(game.Bob, damage, game.Alice)).Should().BeFalse("only its controller activates it");
        (await game.ActivateAsync(game.Alice, damage, target)).Should().BeTrue();
        source.Counters.Count(CounterType.Charge).Should().Be(0);
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(kind == "player" ? life - 5 : life);
        walker.Counters.Count(CounterType.Loyalty).Should().Be(kind == "player" ? loyalty : loyalty - 5);
        other.Counters.Count(CounterType.Charge).Should().Be(9);
    }

    // CR 614.16, 707.2: an opponent's replacement halves the counter away on each source, and a token copy starts with none.
    [Fact]
    public async Task AnOpponentsReplacementStopsTheCounterAndACopyCountsItsOwn()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var source = (Permanent)game.Place(game.Alice, Research);
        using (game.Game.EnterScope()) source.Counters.Add(CounterType.Charge, 3);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = TokenFactory.CreateCopies(source, game.Alice, zones: game.Services.Zones).Single();
        copy.Counters.Count(CounterType.Charge).Should().Be(0);

        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        await game.ResolveAsync();
        (source.Counters.Count(CounterType.Charge), copy.Counters.Count(CounterType.Charge)).Should().Be((4, 1));

        await ScenarioKit.PutReplacement(game, game.Bob, Doubler);
        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        await game.ResolveAsync();
        (source.Counters.Count(CounterType.Charge), copy.Counters.Count(CounterType.Charge)).Should().Be((4, 1));
    }
}
