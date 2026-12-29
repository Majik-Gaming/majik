using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlayersDiscardInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenSpellbombDrawsForItsActivatorAfterItIsSacrificed(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bomb = (Permanent)game.Place(game.Alice, "Necrogen Spellbomb");
        var player = game.Players.Last();
        bomb.ChangeController(player);
        var libraryCard = game.Place(player, "Forest", ZoneType.Library);
        var draw = Assert.Single(bomb.Abilities.OfType<ActivatedAbility>(), ability => ability.TargetRequests.Count == 0);
        game.SetTurn(player);
        game.AddMana(player, "C");

        Assert.True(await game.ActivateAsync(player, draw));
        Assert.Equal(ZoneType.Graveyard, bomb.Zone);
        await game.ResolveAsync();

        Assert.Same(libraryCard, Assert.Single(player.Zones.Hand.CardsView));
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
    }

    [Fact]
    public async Task EachAttackNamesItsOwnDefenderIncludingAnAttackedPlaneswalkersController()
    {
        const string name = "Shrieking Specter";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(alice: new(Deck: ["Forest"]), definitions: ReadCard(name));
        var first = (Permanent)game.Place(game.Alice, name);
        var second = (Permanent)game.Place(game.Alice, name);
        var walker = (Permanent)await game.EnterAsync(game.Carol, "Jace Beleren");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        DiscardInstructionGame.FillHands(game);
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(first, game.Bob), new AttackerDeclaration(second, walker)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, discards.Count);
        Assert.Single(discards, discard => discard.Player == game.Bob);
        Assert.Single(discards, discard => discard.Player == game.Carol);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheUpkeepTriggerDiscardsFromTheActivePlayersHand(int seats)
    {
        const string name = "Bottomless Pit";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: ReadCard(name));
        game.Place(game.Alice, name);
        DiscardInstructionGame.FillHands(game);
        var discards = game.Record<DiscardedEvent>();
        game.SetTurn(game.Bob);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Same(game.Bob, Assert.Single(discards).Player);
    }

    [Fact]
    public async Task RandomDiscardsUseTheGameSeedAndNeverAskAnySeat()
    {
        const string name = "Hymn to Tourach";
        var definition = ReadCard(name);
        async Task<string[]> Play(int seed)
        {
            using var game = new TestGame(seed: seed, definitions: definition);
            game.SetTurn(game.Alice);
            DiscardInstructionGame.FillHands(game);
            var log = new DecisionLog();
            log.Attach(game.Game);
            var events = game.Record<DiscardedEvent>();
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, "BB");
            Assert.True(await game.CastAsync(game.Alice, card, game.Bob),
                string.Join("; ", game.Script(game.Alice).ActionsReversed));
            await game.ResolveAsync();

            Assert.Equal(2, events.Count);
            Assert.All(events, discard => Assert.Same(game.Bob, discard.Player));
            Assert.DoesNotContain(log.Entries, entry => entry.Decision is ChooseOne<ICard>
                { Context.Reason: DecisionReason.FromHand });
            return [.. events.Select(discard => discard.Card.Name)];
        }

        Assert.Equal(await Play(17), await Play(17));
        var hit = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 0; seed < 200; seed++) hit.UnionWith(await Play(seed));
        Assert.Equal(5, hit.Count);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    public async Task TheSpellAndItsCopyUseTheAnnouncedX(int x, bool copy)
    {
        const string name = "Mind Twist";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: ReadCard(name));
        game.SetTurn(game.Alice);
        DiscardInstructionGame.FillHands(game);
        var discarded = game.Record<DiscardedEvent>();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.AddMana(game.Alice, x == 0 ? "B" : $"{x}B");
        game.Script(game.Alice).QueueX(x);
        Assert.True(await game.CastAsync(game.Alice, card), string.Join("; ", game.Script(game.Alice).ActionsReversed));
        Assert.Equal(x, Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ChosenX);
        if (copy) await ScenarioKit.CopyAndResolve(game, game.Players.Last(), [game.Carol]);
        else await game.ResolveAsync();

        Assert.Equal(x, discarded.Count(item => item.Player == game.Bob));
        Assert.Equal(copy ? x : 0, discarded.Count(item => item.Player == game.Carol));
        Assert.Equal(copy ? 2 * x : x, discarded.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task FourWholeHandsMoveInOneBatchWithoutPrompts(int cards)
    {
        const string name = "Mindslicer";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: ReadCard(name));
        var slicer = game.Place(game.Alice, name);
        foreach (var seat in game.Players)
            for (var i = 0; i < cards; i++) game.Place(seat, "Swamp", ZoneType.Hand);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var events = game.Record<DiscardedEvent>();

        game.Leave(slicer, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.All(game.Players, seat => Assert.Equal(0, seat.Zones.Hand.Count));
        Assert.Equal(4 * cards, events.Count);
        if (cards != 0) Assert.Single(events.Select(item => item.Together).Distinct());
        Assert.DoesNotContain(log.Entries, entry => entry.Decision is ChooseOne<ICard>
            { Context.Reason: DecisionReason.FromHand });
    }
}
