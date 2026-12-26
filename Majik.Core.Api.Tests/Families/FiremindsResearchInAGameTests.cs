using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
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
}
