using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>The same protections on definition cards, the source's and the spell's own, under "counter unless its
/// controller pays", a fork of the game and a saved game replayed (CR 101.2, 113.6g, 118.12).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class DefinedCannotBeCounteredInAGameTests
{
    // CR 118.12: the controller is still asked to pay; whatever they answer, the spell stays.
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task ManaLeakStillAsksAndCountersNothing(bool fourSeats, bool pays)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        var countered = game.Record<SpellCounteredEvent>();
        var stomper = game.Place(game.Alice, "Terra Stomper", ZoneType.Hand);
        var spell = await Cast(game, game.Alice, stomper, "3GGG");
        var leak = game.Place(opponent, "Mana Leak", ZoneType.Hand);
        await Cast(game, opponent, leak, "1U", spell);
        game.AddMana(game.Alice, "CCC");
        game.Script(game.Alice).QueueYesNo(pays);

        await game.ResolveAsync();

        countered.Should().BeEmpty();
        stomper.Zone.Should().Be(ZoneType.Battlefield);
        leak.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.Total.Should().Be(pays ? 0 : 3, "only a payment spends the mana");
    }

    [Theory]
    [InlineData("Gaea's Herald", "Grizzly Bears", "1G")]
    [InlineData("Forest", "Terra Stomper", "3GGG")]
    public async Task AForkWithTheSpellOnTheStackStillProtectsIt(string source, string name, string mana)
    {
        using var game = AtSeats(false);
        game.Place(game.Alice, source);
        await Cast(game, game.Alice, game.Place(game.Alice, name, ZoneType.Hand), mana);

        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var forked = Assert.IsType<Spell>(Assert.Single(copy.State.Stack!.GetAll()));

        forked.Should().NotBeSameAs(game.Services.Stack.Top);
        CounterRules.CanBeCountered(forked).Should().BeFalse();
    }

    // A save is the seed and the commands, played again: with the protected spell and the counterspell on the stack the
    // answer is the same, and the finished game ends as it did.
    [Theory]
    [InlineData("Gaea's Herald", "Grizzly Bears", 2)]
    [InlineData("Forest", "Terra Stomper", 6)]
    public async Task ASavedGameReplaysTheProtectedSpell(string source, string name, int lands)
    {
        const int Seed = 352985;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var live = table.Facade;
        var protectedCard = table.In(table.Alice, ZoneType.Hand, name);
        var counter = table.In(table.Bob, ZoneType.Hand, "Counterspell");
        GameSnapshot? saved = null;

        await table.RunAsync(_ =>
        {
            Save();
            return protectedCard.Zone == ZoneType.Hand && table.AliceTurn && table.IsMain && table.StackCount == 0
                ? LiveTable.Cast(protectedCard) : null;
        }, _ =>
        {
            Save();
            if (counter.Zone != ZoneType.Hand || live.LiveStack.Top is not Spell spell) return null;
            table.PreferTargets.Add(spell.Id);
            return LiveTable.Cast(counter);
        });

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull("both spells were on the stack");
        counter.Zone.Should().Be(ZoneType.Graveyard);
        protectedCard.Zone.Should().Be(ZoneType.Battlefield);

        using var replay = await Replay(saved!);
        var again = replay.LiveStack.GetAll().OfType<Spell>().Single(s => s.Card.Name == name);
        CounterRules.CanBeCountered(again).Should().BeFalse("the replayed game asks the same");

        void Save()
        {
            if (table.StackCount == 2) saved ??= live.SaveSnapshot();
        }

        LiveTable Position()
        {
            var alice = new Seat(Hand: [name], Battlefield: [source, .. Enumerable.Repeat("Forest", lands)]);
            var bob = new Seat(Hand: ["Counterspell"], Battlefield: ["Island", "Island"], Library: ["Island"]);
            var made = LiveTable.Create(alice, bob);
            made.KeepOpeningHands = true;
            return made;
        }

        async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var sameIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
        }
    }

    private static async Task<Spell> Cast(TestGame game, Player player, ICard card, string mana, params object[] targets)
    {
        game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue("{0} is cast", card.Name);
        return Assert.IsType<Spell>(game.Services.Stack.Top);
    }

    private static TestGame AtSeats(bool fourSeats) => new(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Island"]),
        carol: fourSeats ? new() : null, dave: fourSeats ? new(Deck: ["Island"]) : null);
}
