using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class FilteredCreatureTokenEntriesInAGameTests
{
    private const string Lathliss = "Lathliss, Dragon Queen";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheEngineAdmitsBothCards(int seats) =>
        CardPlayability.RefusedIn([Lathliss, "Knightfisher"], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [Fact]
    public async Task TwoNontokenDragonsEnterTogether_AndTheirFiringsSurviveABlink()
    {
        using var game = new TestGame();
        var queen = (Permanent)game.Enter(game.Alice, Lathliss);
        game.Services.Triggers.PendingCount.Should().Be(0, "another excludes the source's own entry");
        var dragons = new[] { "Shivan Dragon", "Universal Automaton" }
            .Select(name => game.Place(game.Alice, name, ZoneType.Hand)).ToArray();
        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
            foreach (var dragon in dragons)
                game.Services.Zones.MoveCard(dragon, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

        game.Services.Triggers.PendingCount.Should().Be(2, "CR 603.2c: both the Dragon and the changeling entered");
        game.Leave(queen, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(queen, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(2, "the new object does not join the two old firings");

        await game.ResolveAsync();

        var tokens = game.Players.SelectMany(player => player.Zones.Battlefield.GetCards()).OfType<Permanent>().Where(c => c.IsToken);
        new TriggeredCreatureToken(5, 5, ManaColor.Red, CardSubtype.Dragon, true).Compare(game.Alice, tokens, 2);
        game.Services.Triggers.PendingCount.Should().Be(0, "the tokens do not trigger a nontoken entry ability");
    }

    [Fact]
    [Validates(Lathliss, 3)]
    public async Task ThePumpPaysEachTimeAndFindsTheActivatingPlayersDragonsAtResolution()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Forest", "Forest"]));
        var queen = (Permanent)game.Place(game.Alice, Lathliss);
        var dragon = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        var other = (Permanent)game.Place(game.Bob, "Shivan Dragon");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = queen.EffectiveAbilities.OfType<ActivatedAbility>().Single();
        game.SetTurn(game.Alice);

        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse("{R} does not pay {1}{R}");
        game.Alice.ManaPool.Total.Should().Be(1);
        game.AddMana(game.Alice, "2R");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0, "each activation paid {1}{R}");
        queen.IsTapped.Should().BeFalse();

        queen.ChangeController(game.Bob);
        var late = (Permanent)game.Enter(game.Alice, "Universal Automaton");
        await game.ResolveAsync();

        (dragon.GetEffectivePower(), dragon.GetEffectiveToughness()).Should().Be((7, 5));
        (late.GetEffectivePower(), late.GetEffectiveToughness()).Should().Be((3, 1), "it was a Dragon at resolution");
        queen.GetEffectivePower().Should().Be(6, "the source now belongs to the other side");
        other.GetEffectivePower().Should().Be(5);
        bear.GetEffectivePower().Should().Be(2);

        await game.RunTurnAsync(game.Alice, turn: 1);
        dragon.GetEffectivePower().Should().Be(5, "CR 514.2 removes until-end-of-turn effects");
        late.GetEffectivePower().Should().Be(1);
    }
}
