using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class SinsOfTheFatherThreeSeatTests
{
    private const string Name = "Sins of the Father";

    [Fact]
    [ThreeSeatProof(Name, 1, OpponentWordings.EachOpponent)]
    [ThreeSeatProof(Name, 2, OpponentWordings.EachOpponent)]
    [ThreeSeatProof(Name, 3, OpponentWordings.EachOpponent)]
    public Task EachChapterReachesBothOpponents() => PlayChapters(3);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task EachChapterRunsInOrder(int seats) => PlayChapters(seats);

    // CR 715.2–4: cast the printed card and advance it once per turn.
    private static async Task PlayChapters(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var creatures = game.Players.Skip(1).Select(player => game.Place(player, "Grizzly Bears")).ToArray();
        var ownCreature = game.Place(game.Alice, "Grizzly Bears");
        var target = game.Players[^1];
        var land = game.Place(target, "Forest", ZoneType.Graveyard);
        var deaths = game.Record<PermanentSacrificedEvent>();
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);

        var saga = (Permanent)game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "3BR");
        (await game.CastAsync(game.Alice, saga)).Should().BeTrue();
        await game.ResolveAsync();

        saga.Counters.Count(CounterType.Lore).Should().Be(1);
        deaths.Select(death => death.SacrificedCard).Should().Equal(creatures);
        ownCreature.Zone.Should().Be(ZoneType.Battlefield);
        Klingons().Should().BeEmpty();

        await game.RunTurnAsync(game.Alice, turn: 2);

        saga.Counters.Count(CounterType.Lore).Should().Be(2);
        saga.Zone.Should().Be(ZoneType.Battlefield);
        var tokens = Klingons().ToArray();
        tokens.Should().HaveCount(seats - 1).And.OnlyContain(token =>
            token.GetEffectivePower() == 2 && token.GetEffectiveToughness() == 1
            && token.GetEffectiveColors().Contains(ManaColor.Red) && token.HasEffectiveKeyword("Haste"));
        tokens.Should().OnlyContain(token => CurrentCharacteristics.HasSubtype(token, CardSubtype.Warrior));
        foreach (var player in game.Players)
            player.LifeTotal.Should().Be(life[player]);

        game.Script(game.Alice).QueueTargets([target]);
        await game.RunTurnAsync(game.Alice, turn: 3);

        land.Zone.Should().Be(ZoneType.Exile);
        creatures[^1].Zone.Should().Be(ZoneType.Exile);
        creatures.SkipLast(1).Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
        foreach (var player in game.Players)
            player.LifeTotal.Should().Be(life[player] - (player == game.Alice ? 0 : 1));
        saga.Zone.Should().Be(ZoneType.Graveyard);
        deaths.Count(death => ReferenceEquals(death.SacrificedCard, saga)).Should().Be(1);

        IEnumerable<Permanent> Klingons() => game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(token => token.IsToken && CurrentCharacteristics.HasSubtype(token, CardSubtype.Klingon));
    }
}
