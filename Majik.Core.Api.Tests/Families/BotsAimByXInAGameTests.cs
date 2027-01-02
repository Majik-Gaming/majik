using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 601.2b, 601.2c: a bot pays for an X only when that X reaches a target worth the mana, in time.</summary>
public sealed class BotsAimByXInAGameTests
{
    public static TheoryData<int, bool> Seats => new() { { 2, false }, { 2, true }, { 4, false }, { 4, true } };

    [Theory, MemberData(nameof(Seats))]
    public async Task NoBotDestroysItsOwnPermanentWhenTheOpponentsAreOutOfReach(int seats, bool shipped)
    {
        foreach (var (name, land, own, theirs) in new[]
        {
            ("Deepfire Elemental", "Mountain", "Gray Ogre", "Craw Wurm"),
            ("Plaguebearer", "Swamp", "Gray Ogre", "Craw Wurm"),
            ("Gorilla Shaman", "Mountain", "Sol Ring", "Grizzly Bears"),
            ("Hearth Kami", "Mountain", "Sol Ring", "Grizzly Bears"),
        })
        {
            using var board = new Board(seats, shipped);
            board.Put(board.You, name, land, land, land, land, land, own);
            board.Put(board.Foe, theirs);

            await board.PlayARoundAsync();

            Assert.True(board.Activations.Count == 0, $"{name} was activated: {string.Join(", ", board.Activations)}");
            Assert.Contains(board.You.Zones.Battlefield.GetCards(), card => card.Name == own);
            Assert.Contains(board.You.Zones.Battlefield.GetCards(), card => card.Name == name);
        }
    }

    [Theory, MemberData(nameof(Seats))]
    public async Task ATargetTheBotCannotPayForDoesNotTurnTheSpellOnItsOwnCreature(int seats, bool shipped)
    {
        foreach (var (name, lands, own) in new[] { ("Disembowel", 6, "Serra Angel"), ("Killing Glare", 4, "Gray Ogre") })
        {
            using var board = new Board(seats, shipped);
            board.Put(board.You, [own, .. Enumerable.Repeat("Swamp", lands)]);
            board.Put(board.Foe, "Boreal Elemental");
            var spell = board.Game.Place(board.You, name, ZoneType.Hand);

            await board.PlayARoundAsync();

            Assert.Equal(ZoneType.Hand, spell.Zone);
            Assert.Contains(board.You.Zones.Battlefield.GetCards(), card => card.Name == own);
        }
    }

    [Theory, MemberData(nameof(Seats))]
    public async Task ATapOrCantBlockWaitsForAnAttackItCanChange(int seats, bool shipped)
    {
        foreach (var (name, land) in new[] { ("Gridlock", "Island"), ("Wave of Indifference", "Mountain"), ("Word of Binding", "Swamp") })
        foreach (var attacker in new[] { false, true })
        {
            using var board = new Board(seats, shipped);
            board.Put(board.You, [.. Enumerable.Repeat(land, 6)]);
            if (attacker) board.Put(board.You, "Hill Giant", "Hill Giant");
            // Walls: no attack of theirs to stop either.
            board.Put(board.Foe, "Wall of Wood", "Wall of Wood");
            board.Game.Place(board.You, name, ZoneType.Hand);

            await board.PlayARoundAsync(throughOpponents: false);

            Assert.True(board.Casts.Count == (attacker ? 1 : 0),
                $"{name}, {(attacker ? "with" : "without")} an attacker: {string.Join(", ", board.Casts)}");
        }
    }

    [Theory, MemberData(nameof(Seats))]
    public async Task CandelabraIsNotActivatedForNothing(int seats, bool shipped)
    {
        foreach (var name in new[] { "Candelabra of Tawnos", "Magus of the Candelabra" })
        {
            using var board = new Board(seats, shipped);
            board.Put(board.You, name, "City of Traitors");
            board.You.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == "City of Traitors").Tap();
            board.Game.SetTurn(board.You);

            // CR 601.2b: the City is worth untapping, but without mana only X = 0 can be paid.
            Assert.IsType<PriorityAction.PassAction>(
                await board.Bot.ChoosePriorityActionAsync(board.Game.Context(board.You)));
        }
    }

    [Theory, MemberData(nameof(Seats))]
    public async Task GlimpseWaitsForACreatureInsteadOfScryingForACard(int seats, bool shipped)
    {
        using var board = new Board(seats, shipped);
        board.Put(board.You, "Serra Angel", "Plains", "Plains", "Plains", "Plains");
        var spell = board.Game.Place(board.You, "Glimpse the Sun God", ZoneType.Hand);

        await board.PlayARoundAsync();

        Assert.Equal(ZoneType.Hand, spell.Zone);
    }

    private sealed class Board : IDisposable
    {
        internal Board(int seats, bool shipped)
        {
            var deck = new TestSeat(Deck: Enumerable.Repeat("Wastes", 20).ToArray());
            Game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null, playersGame: true, seed: 7626);
            Bot = shipped
                ? new BotPlayerAgent(You, new BotConfig("Default", RandomSeed: 31, Strategy: "heuristic")) : new HeuristicBotAgent();
            Game.SetAgent(You, Bot);
            Game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
                Casts.Add($"{cast.Spell.Card.Name} at {((Spells.Spell)cast.Spell).ChosenX}"));
            Game.Services.EventBus.Subscribe<AbilityActivatedEvent>(activated =>
            {
                if (activated.Ability is ActivatedAbility ability and not IManaAbility)
                    Activations.Add($"{(ability.Source as ICard)?.Name} at {ability.Targets.Count}");
            });
        }

        internal TestGame Game { get; }
        internal IPlayerAgent Bot { get; }
        internal Player You => Game.Alice;
        internal Player Foe => Game.Players[^1];
        internal List<string> Casts { get; } = [];
        internal List<string> Activations { get; } = [];

        internal void Put(Player player, params string[] names)
        {
            foreach (var name in names) ((Permanent)Game.Place(player, name)).ClearSummoningSickness();
        }

        internal Task PlayARoundAsync(bool throughOpponents = true) =>
            Game.PlayOnAsync(You, 3, throughOpponents ? 2 + Game.Players.Count : 3).WaitAsync(HangGuard.Bound);

        public void Dispose() => Game.Dispose();
    }
}
