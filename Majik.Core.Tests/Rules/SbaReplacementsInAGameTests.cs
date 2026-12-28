using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class SbaReplacementsInAGameTests
{
    private const string Legend = "Isamaru, Hound of Konda";

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task LethalAndLegendCommanderQuestionsFollowTurnOrder(int seats, bool activeIsBot)
    {
        using var game = Table(seats);
        var alice = await game.EnterAsync(game.Alice, game.CommandersOf(game.Alice).Single());
        var bob = (Permanent)await game.EnterAsync(game.Bob, game.CommandersOf(game.Bob).Single());
        var keep = game.Place(game.Alice, Legend);
        game.Script(game.Alice).QueueChoice(_ => [keep]);
        if (activeIsBot) game.SetAgent(game.Bob, new HeuristicBotAgent());
        else game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(false);
        Redirect(game, ZoneType.Hand);
        Fx.DealDamage(bob, 2);
        var asked = new List<string>();
        var moves = game.Record<CardMovedEvent>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is not YesNo) return;
            asked.Add(answer.Decision.For.Name);
            alice.Zone.Should().Be(ZoneType.Battlefield);
            bob.Zone.Should().Be(ZoneType.Battlefield);
        };

        await game.ResolveAsync();

        asked.Should().Equal(game.Bob.Name, game.Alice.Name);
        alice.Zone.Should().Be(ZoneType.Hand);
        bob.Zone.Should().Be(ZoneType.Command);
        moves.Single(move => move.Card == alice).Simultaneous.Should().Be(moves.Single(move => move.Card == bob).Simultaneous);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASharedOneShotCanBeSpentOnTheSecondCreature(int seats)
    {
        using var game = Table(seats);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Runeclaw Bear");
        Redirect(game, ZoneType.Exile, oneShot: true);
        game.Script(game.Bob).QueueChoice(_ => [second]);
        Fx.DealDamage(first, 2);
        Fx.DealDamage(second, 2);

        await game.ResolveAsync();

        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CompetingReplacementsAskTheActiveSeatFirstAndAnExiledCommanderIsAskedLater(int seats, bool returnIt)
    {
        using var game = Table(seats);
        var alice = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bob = (Permanent)await game.EnterAsync(game.Bob, game.CommandersOf(game.Bob).Single());
        Redirect(game, ZoneType.Exile);
        Redirect(game, ZoneType.Hand);
        Fx.DealDamage(alice, 2);
        Fx.DealDamage(bob, 2);
        var asked = new List<string>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision.Context.Reason != DecisionReason.ReplacementOrder) return;
            asked.Add(answer.Decision.For.Name);
            alice.Zone.Should().Be(ZoneType.Battlefield);
            bob.Zone.Should().Be(ZoneType.Battlefield);
            alice.MarkedDamage.Should().Be(2);
            bob.MarkedDamage.Should().Be(2);
        };
        game.Script(game.Bob).QueueReplacementOrder(0);
        game.Script(game.Alice).QueueReplacementOrder(1);
        game.Script(game.Bob).QueueYesNo(returnIt);
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        asked.Should().Equal(game.Bob.Name, game.Alice.Name);
        moves.Single(move => move.Card == alice).ToZone.Should().Be(ZoneType.Hand);
        moves.Where(move => move.Card == bob).Select(move => move.ToZone).Should()
            .Equal(returnIt ? [ZoneType.Exile, ZoneType.Command] : [ZoneType.Exile]);
        game.Script(game.Bob).YesNoAsked.Should().ContainSingle();
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task RegenerationDoesNotReplaceAnIndependentLegendMove(int seats, bool stored)
    {
        using var game = Table(seats);
        var keep = game.Place(game.Bob, Legend);
        var doomed = (Permanent)game.Place(game.Bob, Legend);
        if (stored) doomed.AddRegenerationShield();
        else game.Services.Replacements.Register(new RegenerationShieldEffect(doomed));
        game.Script(game.Bob).QueueChoice(_ => [keep]);
        Fx.DealDamage(doomed, 2);
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        keep.Zone.Should().Be(ZoneType.Battlefield);
        var death = moves.Single(move => move.Card == doomed);
        death.ToZone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ArmorAndStoredRegenerationCompeteForDestruction(int seats, bool armorFirst)
    {
        using var game = Table(seats);
        var bearer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Bob, "Pacifism");
        aura.AttachTo(bearer);
        game.Services.Replacements.Register(new Armor(aura, bearer));
        bearer.AddRegenerationShield();
        Fx.DealDamage(bearer, 2);
        game.Script(game.Bob).QueueReplacementOrder(armorFirst ? 1 : 0);

        await game.ResolveAsync();

        game.Script(game.Bob).ReplacementOrdersAsked.Should().ContainSingle();
        bearer.Zone.Should().Be(ZoneType.Battlefield);
        bearer.MarkedDamage.Should().Be(0);
        bearer.IsTapped.Should().Be(!armorFirst);
        bearer.RegenerationShieldCount.Should().Be(armorFirst ? 1 : 0);
        aura.Zone.Should().Be(armorFirst ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 702.89a. Model the competing replacement and its contributed move
    // without adding a card definition.
    private sealed class Armor(Permanent aura, Permanent bearer) : IReplacementEffect<DestroyIntent>, IReplacementSource
    {
        public bool OneShot => false;
        public object Tag => this;
        public string SourceName => "Umbra armor";
        public bool Applies(DestroyIntent intent, IReadOnlyList<object> history) => intent.Target == bearer;
        public DestroyIntent? Preview(DestroyIntent intent, IReadOnlyList<object> history) => null;
        public string Instead(DestroyIntent intent) => "the Aura is destroyed";
        public DestroyIntent? Replace(DestroyIntent intent, IReadOnlyList<object> history) =>
            throw new InvalidOperationException("The armor replacement must be awaited.");

        public async ValueTask<DestroyIntent?> ReplaceAsync(DestroyIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
        {
            intent.StageDamageRemoval!.Invoke();
            await aura.Owner!.Game!.Services.Zones.MoveCardsToAsync([new(aura, ZoneType.Graveyard)], ctx);
            return null;
        }
    }

    [Fact]
    public async Task RediscoveryReleasesAOneShotReservedBeforeAConcession()
    {
        using var game = Table(4);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var later = (Permanent)await game.EnterAsync(game.Alice, game.CommandersOf(game.Alice).Single());
        var exile = new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == first && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true);
        game.Services.Replacements.Register(exile);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == later && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Hand }));
        Fx.DealDamage(first, 2);
        Fx.DealDamage(later, 2);
        var leaving = game.Players[3];
        Task? departure = null;
        game.Script(game.Alice).QueueYesNo(true);
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is not YesNo) return;
            game.Services.Replacements.Registered<ZoneMoveIntent>().Should().Contain(exile);
            departure ??= game.Game.ConcedeWhenNextChecked(leaving);
        };
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == first) leaving.HasLost.Should().BeTrue();
        });

        await game.ResolveAsync();

        await departure!;
        first.Zone.Should().Be(ZoneType.Exile);
        later.Zone.Should().Be(ZoneType.Command);
        game.Services.Replacements.Registered<ZoneMoveIntent>().Should().NotContain(exile);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
    }

    [Theory]
    [InlineData(2, ZoneType.Exile)]
    [InlineData(4, ZoneType.Battlefield)]
    public async Task ImmediateReturnWaitsForAContinuingGame(int seats, ZoneType destination)
    {
        using var game = Table(seats);
        using var scope = game.Game.EnterScope();
        var source = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var held = game.Place(game.Alice, "Runeclaw Bear");
        var context = ResolutionContext.For(game.Bob, null, null, null, source: source) with { SourceObject = source.Ref };
        (await ExileUntilSourceLeaves.For(source, game.Bob).ExileAsync(context, held)).Should().BeTrue();
        var lossObserved = false;
        game.Services.EventBus.Subscribe<PlayerLostEvent>(_ => lossObserved = true);
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == held) lossObserved.Should().BeTrue();
        });
        Fx.DealDamage(source, 2);
        Fx.LoseLife(game.Bob, game.Bob.LifeTotal);

        await game.ResolveAsync();

        lossObserved.Should().BeTrue();
        held.Zone.Should().Be(destination);
    }

    // CR 614.1. The view is only for questions. Every Commander game has a zone replacement registered.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeathNothingReplacesPreparesNoQuestions(int seats)
    {
        using var game = Table(seats);
        var view = game.Services.Triggers.ReturnView!;
        var built = 0;
        game.Services.Triggers.ReturnView = player => { built++; return view(player); };
        var plain = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Fx.DealDamage(plain, 2);

        await game.ResolveAsync();

        plain.Zone.Should().Be(ZoneType.Graveyard);
        built.Should().Be(0);

        Redirect(game, ZoneType.Exile);
        var replaced = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Fx.DealDamage(replaced, 2);
        await game.ResolveAsync();

        replaced.Zone.Should().Be(ZoneType.Exile);
        built.Should().Be(1);
    }

    // CR 104.1, 104.2a. The other player has won: there is nothing left to choose.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NobodyIsAskedOnceTheLossesEndTheGame(bool order)
    {
        using var game = Table(2);
        var dying = order ? (Permanent)game.Place(game.Alice, "Grizzly Bears")
            : (Permanent)await game.EnterAsync(game.Alice, game.CommandersOf(game.Alice).Single());
        Redirect(game, ZoneType.Hand);
        if (order) Redirect(game, ZoneType.Exile);
        Fx.DealDamage(dying, 2);
        Fx.LoseLife(game.Alice, game.Alice.LifeTotal);
        var asked = 0;
        game.Services.Decisions.Decided += _ => asked++;

        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue();
        asked.Should().Be(0);
    }

    // CR 616.1. An answer stands for the same choice only: what Dave's effect offered went with him.
    [Fact]
    public async Task AConcessionThatChangesTheReplacementsAsksAgain()
    {
        using var game = Table(4);
        var bobs = (Permanent)game.Place(game.Bob, "Runeclaw Bear");
        var alices = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var daves = new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile });
        game.Services.Replacements.Register(daves);
        Redirect(game, ZoneType.Hand);
        Redirect(game, ZoneType.Library);
        game.Services.EventBus.Subscribe<PlayerLostEvent>(_ => game.Services.Replacements.Unregister(daves));
        Fx.DealDamage(alices, 2);
        Fx.DealDamage(bobs, 2);
        game.Script(game.Bob).QueueReplacementOrder(0);
        game.Script(game.Bob).QueueReplacementOrder(1);
        game.Script(game.Alice).QueueReplacementOrder(0);
        game.Script(game.Alice).QueueReplacementOrder(0);
        var asked = new List<string>();
        Task? departure = null;
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision.Context.Reason != DecisionReason.ReplacementOrder) return;
            asked.Add(answer.Decision.For.Name);
            if (answer.Decision.For == game.Alice) departure ??= game.Game.ConcedeWhenNextChecked(game.Players[3]);
        };

        await game.ResolveAsync();

        await departure!;
        asked.Should().Equal(game.Bob.Name, game.Alice.Name, game.Bob.Name, game.Alice.Name);
        bobs.Zone.Should().Be(ZoneType.Library);
        alices.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 603.10a,f, 800.4a. The listener leaves in the check in which its owner loses, after a question about its own
    // move. It is matched on the board before the check and belongs to the player who controlled it there.
    [Fact]
    public async Task ALossListenerThatLeavesInTheSameCheckTriggersForItsController()
    {
        using var game = Table(4);
        var listener = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        listener.ChangeController(game.Alice);
        var resolved = new List<Guid>();
        var trigger = new TriggeredAbility(listener, game.Bob,
            new EventTriggerCondition<PlayerLostEvent>((_, _) => listener.IsPresentOnBattlefield),
            effects: [new Effect("Record the controller", context =>
            {
                resolved.Add(context.Controller.Id);
                return ValueTask.CompletedTask;
            })]);
        listener.AddAbility(trigger);
        game.Services.Triggers.RegisterTriggeredAbility(trigger);
        Redirect(game, ZoneType.Exile);
        Redirect(game, ZoneType.Hand);
        game.Script(game.Alice).QueueReplacementOrder(0);
        var moves = game.Record<CardMovedEvent>();
        Fx.DealDamage(listener, 2);
        Fx.LoseLife(game.Bob, game.Bob.LifeTotal);

        await game.ResolveAsync();

        moves.First(move => move.Card == listener).ToZone.Should().Be(ZoneType.Exile);
        listener.HasLeftTheGame.Should().BeTrue();
        resolved.Should().Equal(game.Alice.Id);
    }

    // CR 406.3, 614.6. A card a replacement adds to the event face down keeps the players who may look at it.
    [Fact]
    public async Task AContributedFaceDownExileKeepsItsViewer()
    {
        using var game = Table(2);
        var dying = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var hidden = (Card)game.Place(game.Bob, "Runeclaw Bear");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == dying && move.ToZone == ZoneType.Graveyard,
            (move, _) =>
            {
                game.Services.Zones.ExileFaceDown(hidden, ZoneType.Battlefield, [game.Alice]);
                return move with { ToZone = ZoneType.Exile };
            }));
        Fx.DealDamage(dying, 2);

        await game.ResolveAsync();

        dying.Zone.Should().Be(ZoneType.Exile);
        hidden.IsExiledFaceDown.Should().BeTrue();
        hidden.FaceDownExileLookers.Should().Equal(game.Alice);
    }

    private static void Redirect(TestGame game, ZoneType to, bool oneShot = false) =>
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = to }, oneShot: oneShot, tag: $"Move to {to}"));

    private static TestGame Table(int seats)
    {
        var extra = seats == 4 ? new TestSeat(Commanders: ["Thalia, Guardian of Thraben"]) : null;
        var game = new TestGame(new TestSeat(Commanders: [Legend]),
            new TestSeat(Commanders: ["Ragavan, Nimble Pilferer"]), extra, format: GameFormat.Commander, dave: extra);
        game.SetTurn(game.Bob);
        return game;
    }
}
