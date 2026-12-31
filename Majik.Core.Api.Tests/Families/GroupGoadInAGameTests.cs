using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupGoadInAGameTests
{
    private const string Decorum = "Disrupt Decorum";
    private const string DecorumMana = "2RR";

    // CR 115.10a, 608.2c, 701.15: the instruction names a group at resolution and chooses no targets.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DecorumGoadsTheGroupPresentAtResolution(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var own = Put(game, game.Alice, "Grizzly Bears");
        var hexproof = Put(game, game.Bob, "Carnage Tyrant");
        hexproof.Tap();
        var land = Put(game, game.Bob, "Forest");
        await CastDecorum(game, game.Alice);

        var before = await ScenarioKit.Cast(game, game.Bob, "Spectral Sailor", "U");
        await game.ResolveAsync();
        var after = (Permanent)await game.EnterAsync(game.Bob, "Hill Giant");

        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(hexproof));
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder((Permanent)before));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(own));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(land));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(after));
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TauntKeepsItsOriginalGroupUntilTheCastersNextTurn(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Forest"]));
        var creature = Put(game, game.Bob, "Grizzly Bears");
        game.Game.Goad(game.Alice, creature);
        game.Game.Goad(game.Bob, creature);

        await ScenarioKit.Cast(game, game.Alice, "Taunt from the Rampart", "3RW");
        await game.ResolveAsync();
        var late = Put(game, game.Bob, "Hill Giant");
        Assert.True(game.Services.Effects.HasRestriction(creature, CombatRestriction.CannotBlock));
        Assert.False(game.Services.Effects.HasRestriction(late, CombatRestriction.CannotBlock));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(late));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.True(game.Services.Effects.HasRestriction(creature, CombatRestriction.CannotBlock));

        await game.RunTurnAsync(game.Alice);
        Assert.False(game.Services.Effects.HasRestriction(creature, CombatRestriction.CannotBlock));
        Assert.Equal([game.Bob.Id], game.Game.GoaderIdsInTurnOrder(creature));
    }

    // CR 400.7, 701.15b: the designation stays with a stolen creature even after it loses its abilities.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDesignationSurvivesControlAndAbilityLossButNotBlink(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var creature = Put(game, game.Bob, "Birds of Paradise");
        Assert.True(creature.HasEffectiveKeyword("Flying"));
        await CastDecorum(game, game.Alice);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Kenrith's Transformation", "1G", creature);
        await game.ResolveAsync();
        Assert.False(creature.HasEffectiveKeyword("Flying"));
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(creature));

        game.Services.Effects.Register(ControlEffects.Gain(creature, game.Alice));
        Assert.Same(game.Alice, creature.Controller);
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(creature));
        creature.ClearSummoningSickness();
        var request = Request(game, game.Alice);
        Assert.Equal(2, request.RequirementsObeyed(creature, game.Bob));
        Assert.Equal([creature], request.MustAttack);

        game.SetTurn(game.Bob, turn: 2);
        await CastDecorum(game, game.Bob);
        await game.ResolveAsync();
        Assert.Equal(new[] { game.Alice.Id, game.Bob.Id }.Order(), game.Game.GoaderIdsInTurnOrder(creature)!.Order());
        Assert.Equal(3, Request(game, game.Alice).RequirementsObeyed(creature, game.Bob));

        await ScenarioKit.Cast(game, game.Alice, "Cloudshift", "W", creature);
        await game.ResolveAsync();
        // Cloudshift returns the card under its caster's control. It is a new object.
        var returned = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Battlefield.CardsView));
        Assert.Equal("Birds of Paradise", returned.Name);
        Assert.True(returned.HasEffectiveKeyword("Flying"));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(returned));
    }

    // CR 707.10, 701.15c–d: each copy uses its own controller, and a second cast by the same seat adds nothing.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyUsesItsControllerAndTheSameGoaderDoesNotAddWeight(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var copier = seats == 4 ? game.Carol : game.Bob;
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, copier, "Hill Giant");
        var shared = seats == 4 ? Put(game, game.Bob, "Grizzly Bears") : null;
        await ScenarioKit.CastAndCopy(game, game.Alice, copier, Decorum, DecorumMana);
        await CastDecorum(game, game.Alice);
        await game.ResolveAsync();

        Assert.Equal([copier.Id], game.Game.GoaderIdsInTurnOrder(mine));
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(theirs));
        if (shared is not null)
        {
            Assert.Equal([game.Alice.Id, copier.Id], game.Game.GoaderIdsInTurnOrder(shared));
            var request = Request(game, game.Bob);
            Assert.Equal(3, request.RequirementsObeyed(shared, game.Alice));
            Assert.Equal(3, request.RequirementsObeyed(shared, copier));
            Assert.Equal(4, request.RequirementsObeyed(shared, game.Players[3]));
        }
    }

    // CR 508.1c–d, 701.15b: an attack tax can be declined, and defender cannot be ignored.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotDeclaresAFreeLegalAttackWhenOneExists(int seats, bool taxed)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var attacker = Put(game, game.Bob, "Grizzly Bears");
        var wall = Put(game, game.Bob, "Wall of Stone");
        if (taxed)
            foreach (var player in game.Players.Where(p => p != game.Bob && (seats == 2 || p != game.Players[3])))
                Put(game, player, "Ghostly Prison");
        await CastDecorum(game, game.Alice);
        await game.ResolveAsync();
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(wall));
        attacker.ClearSummoningSickness();
        wall.ClearSummoningSickness();
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers, turn: 2);
        var request = Request(game, game.Bob);
        Assert.Equal([attacker], request.Eligible);
        var mustAttack = seats != 2 || !taxed;
        Assert.Equal(mustAttack ? [attacker] : Array.Empty<Permanent>(), request.MustAttack);
        var bot = BotSeat.Create(game.Bob, "Goad", seed: 125);
        var plan = await bot.DeclareAttackersAsync(game.Context(game.Bob).Declaring(request), request.Eligible)
            .WaitAsync(HangGuard.Bound);
        Assert.Null(request.Check(plan));

        var attacks = game.Record<CreatureAttacksEvent>();
        game.SetAgent(game.Bob, bot);
        await game.PlayOnAsync(game.Bob, 2, 2).WaitAsync(HangGuard.Bound);
        if (!mustAttack)
        {
            Assert.Empty(attacks);
            return;
        }
        var attack = Assert.Single(attacks);
        Assert.Same(attacker, attack.Attacker);
        if (seats == 2) Assert.Same(game.Alice, attack.DefendingPlayer);
        else if (taxed) Assert.Same(game.Players[3], attack.DefendingPlayer);
        else Assert.Contains(attack.DefendingPlayer, game.Players.Skip(2));
    }

    // CR 608.2c: who controls a creature, and whether it is one, is read as the spell resolves.
    [Fact]
    public async Task AStolenCreatureIsLeftOutAndALandThatBecameACreatureIsGoaded()
    {
        using var game = new TestGame();
        var stolen = Put(game, game.Bob, "Grizzly Bears");
        var animated = Put(game, game.Bob, "Mutavault");
        var idle = Put(game, game.Bob, "Mutavault");
        await CastDecorum(game, game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Alice));
        game.AddMana(game.Bob, "C");
        Assert.True(await game.ActivateAsync(game.Bob, animated.Abilities.OfType<IActivatedAbility>().Last()));
        await game.ResolveAsync();

        Assert.Null(game.Game.GoaderIdsInTurnOrder(stolen));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(idle));
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(animated));
    }

    // CR 701.15d: with no creature to goad, or only creatures it has goaded already, the bot keeps the card.
    [Theory]
    [InlineData(2, "none", false)]
    [InlineData(4, "none", false)]
    [InlineData(2, "creature", true)]
    [InlineData(4, "creature", true)]
    [InlineData(2, "goaded", false)]
    [InlineData(4, "goaded", false)]
    [InlineData(4, "goaded by another", true)]
    public async Task TheBotCastsItOnlyWhenItWouldGoadSomething(int seats, string board, bool casts)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        for (var i = 0; i < 4; i++) Put(game, game.Alice, "Mountain");
        Put(game, game.Alice, "Grizzly Bears");
        if (board != "none") Put(game, game.Players[^1], "Hill Giant");
        if (board.StartsWith("goaded", StringComparison.Ordinal))
        {
            var goader = board == "goaded" ? game.Alice : game.Bob;
            game.SetTurn(goader);
            await CastDecorum(game, goader);
            await game.ResolveAsync();
        }
        var card = game.Place(game.Alice, Decorum, ZoneType.Hand);
        game.SetTurn(game.Alice);

        var chosen = await BotSeat.Create(game.Alice, "Goad", seed: 125)
            .ChoosePriorityActionAsync(game.Context(game.Alice)).WaitAsync(HangGuard.Bound);

        Assert.Equal(casts, chosen is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, card));
    }

    // CR 800.4m: the departing copier's goad still counts in Bob's combat and ends before Dave's turn.
    [Fact]
    public async Task ADepartedGoaderExpiresAtItsSeatAndAnExtraTurnExpiresTheRemainingGoad()
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var target = Put(game, game.Bob, "Grizzly Bears");
        target.ClearSummoningSickness();
        var dave = game.Players[3];
        await ScenarioKit.CastAndCopy(game, game.Alice, game.Carol, Decorum, DecorumMana);
        var conceded = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await conceded;
        Assert.True(game.Carol.HasLost);
        Assert.Equal([game.Alice.Id, game.Carol.Id], game.Game.GoaderIdsInTurnOrder(target));
        var request = Request(game, game.Bob);
        Assert.Equal(4, request.RequirementsObeyed(target, dave));
        Assert.NotNull(request.Check(new CombatPlan([new(target, game.Alice)])));
        var combat = new CombatPlan([new(target, dave)]);
        Assert.Null(request.Check(combat));
        game.Script(game.Bob).QueueAttackers(combat);
        await game.PlayOnAsync(game.Bob, 2, 3);
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(target));
        Assert.Equal(2, Request(game, game.Bob).RequirementsObeyed(target, dave));

        game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);
        var starts = game.Record<TurnStartedEvent>();
        await game.PlayOnAsync(game.Bob, 4, 5);
        Assert.Same(game.Alice, Assert.Single(starts).Player);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(target));
        Assert.Equal(0, Request(game, game.Bob).RequirementsObeyed(target, dave));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStackForkPicksItsOwnGroupAndANestedForkExpiresItIndependently(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Hill Giant");
        await CastDecorum(game, game.Alice);
        var fork = Fork(game.Game);
        Assert.True(fork.State.IsComplete);
        var moved = (Permanent)fork.State.CardMap[mine.InstanceId];
        var other = (Permanent)fork.State.CardMap[theirs.InstanceId];
        using (fork.Driver.Open())
        {
            fork.Game.Services.Effects.Register(ControlEffects.Gain(moved, fork.State.PlayerFor(game.Bob)));
            await fork.Driver.PriorityRoundAsync();
        }
        var forkGoader = fork.State.PlayerFor(game.Alice);
        Assert.Equal([forkGoader.Id], fork.Game.GoaderIdsInTurnOrder(moved));
        Assert.Equal([forkGoader.Id], fork.Game.GoaderIdsInTurnOrder(other));
        Assert.Single(game.Services.Stack.GetAll());
        Assert.Null(game.Game.GoaderIdsInTurnOrder(theirs));

        var nested = Fork(fork.Game);
        using (nested.Driver.Open()) await nested.Driver.RunTurnAsync(nested.State.PlayerFor(forkGoader), 2);
        Assert.Null(nested.Game.GoaderIdsInTurnOrder((Permanent)nested.State.CardMap[mine.InstanceId]));
        Assert.Equal([forkGoader.Id], fork.Game.GoaderIdsInTurnOrder(moved));

        await game.ResolveAsync();
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(theirs));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(mine));

        static SandboxGame Fork(Game.Game table) => SandboxGame.From(table.Players, new GameRandom(125),
            _ => new ScriptedAgent { PlainAnswers = true }, table.Services.Stack, table.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    private static AttackRequest Request(TestGame game, Player player) =>
        new(player, CombatDeclarationRules.EligibleAttackers(player, game.Players, game.Services.Effects),
            game.Players, game.Services.Effects, game.Services.AttackRestrictions);

    private static Permanent Put(TestGame game, Player player, string name) =>
        (Permanent)game.Place(player, name, ZoneType.Battlefield);

    private static Task<Card> CastDecorum(TestGame game, Player player) =>
        ScenarioKit.Cast(game, player, Decorum, DecorumMana);
}
