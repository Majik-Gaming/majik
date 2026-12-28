using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LinkedCreatureReturnInAGameTests
{
    internal const string Ship = "S.S. Botany Bay";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Ship, 4)]
    public async Task TheWholeShipStoresAndReturnsItsCreatures(int seats)
    {
        Assert.Null(CardImplementation.RefusalOf(Ship));
        using var game = Table(seats);
        var ship = (Permanent)game.Place(game.Alice, Ship, ZoneType.Hand);
        game.AddMana(game.Alice, "3");
        Assert.True(await game.CastAsync(game.Alice, ship));
        await game.ResolveAsync();

        var own = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        var opponents = game.Players.Skip(1).Select(player => game.Place(player, "Grizzly Bears", ZoneType.Graveyard)).ToArray();
        game.Script(game.Alice).QueueFromPile(own);
        Assert.True(await game.ActivateAsync(game.Alice, Activation(ship, station: false)));
        await game.ResolveAsync();
        Assert.True(ship.IsTapped);
        Assert.Equal(ZoneType.Exile, own.Zone);
        Assert.All(opponents, card => Assert.Equal(ZoneType.Exile, card.Zone));

        foreach (var name in new[] { "Hill Giant", "Hill Giant", "Llanowar Elves", "Llanowar Elves" })
        {
            var pilot = (Permanent)game.Place(game.Alice, name);
            game.Script(game.Alice).QueueChoice(_ => [pilot]);
            Assert.True(await game.ActivateAsync(game.Alice, Activation(ship, station: true)));
            await game.ResolveAsync();
            Assert.True(pilot.IsTapped);
            if (ship.Counters.Count(CounterType.Charge) != 7) continue;
            Assert.False(ship.IsEffectivelyCreature());
            Assert.False(ship.HasEffectiveKeyword("Flying"));
        }
        Assert.Equal(8, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.IsEffectivelyCreature());
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((3, 5), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));

        ship.Untap();
        ship.ClearSummoningSickness();
        // A ground blocker cannot stop the flying ship.
        game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(ship, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Same(game.Alice, own.Controller);
        Assert.All(opponents, card => Assert.Equal(ZoneType.Exile, card.Zone));

        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        ship.Untap();
        var next = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        await Store(game, ship, game.Alice, next);
        Assert.Equal(ZoneType.Exile, next.Zone);
        using (game.Game.EnterScope()) EffectDef.GrantKeywords.GrantTo(ship, "Double strike");
        var resolved = game.Record<StackObjectResolvedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(ship, game.Bob)]));
        await game.RunTurnAsync(game.Alice, turn: 3);
        Assert.Equal(11, game.Bob.LifeTotal);
        Assert.Equal(2, resolved.Count(item => item.StackObject is TriggeredAbility trigger && trigger.Source == ship));
        Assert.Equal(ZoneType.Battlefield, next.Zone);
    }

    [Theory]
    [InlineData(2, "leave")]
    [InlineData(4, "blink")]
    [InlineData(2, "phase")]
    [InlineData(4, "phase")]
    public async Task ResolutionFindsTheOriginalLinksAndMovesOneEntryBatch(int seats, string change)
    {
        using var game = Table(seats);
        var ship = (Permanent)game.Place(game.Alice, Ship);
        var first = game.Place(game.Alice, "Soul Warden", ZoneType.Graveyard);
        var second = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        var stale = game.Place(game.Alice, "Llanowar Elves", ZoneType.Graveyard);
        await Store(game, ship, game.Alice, first);
        ship.Untap();
        await Store(game, ship, game.Alice, second);
        ship.Untap();
        await Store(game, ship, game.Alice, stale);
        var unlinked = game.Place(game.Alice, "Hill Giant", ZoneType.Exile);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCardTo(stale, ZoneType.Graveyard);
            game.Services.Zones.MoveCardTo(stale, ZoneType.Exile);
        }

        ShipReady(ship);
        var old = ship.Ref;
        var moves = game.Record<CardMovedEvent>();
        Hit(game, ship, game.Bob);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        if (change == "phase") ship.SetPhasedStatus(new(game.Alice.Id));
        else
        {
            game.Leave(ship, ZoneType.Exile);
            if (change == "blink")
            {
                using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(ship, ZoneType.Battlefield, game.Alice);
                Assert.NotEqual(old, ship.Ref);
            }
        }
        await game.ResolveAsync();

        var entries = moves.Where(move => move.Card == first || move.Card == second).ToArray();
        Assert.Equal(2, entries.Length);
        Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.All(entries, entry => Assert.Equal(ZoneType.Battlefield, entry.ToZone));
        Assert.Equal(21, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Exile, unlinked.Zone);
        Assert.Equal(ZoneType.Exile, stale.Zone);
        if (change == "phase") ship.SetPhasedStatus(null);
        if (change == "leave") return;
        ShipReady(ship);
        Hit(game, ship, game.Bob);
        await game.ResolveAsync();
        Assert.Equal(2, moves.Count(move => move.Card == first || move.Card == second));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheHitUsesItsControllerEvenAfterControlChanges(int seats)
    {
        using var game = Table(seats);
        var ship = (Permanent)game.Place(game.Alice, Ship);
        var hers = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        var his = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        await Store(game, ship, game.Alice, hers);
        ShipReady(ship);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(ship, game.Bob));
        Hit(game, ship, game.Alice);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(ship, game.Alice));
        await game.ResolveAsync();
        Assert.Same(game.Bob, his.Controller);
        Assert.Equal(ZoneType.Battlefield, his.Zone);
        Assert.Equal(ZoneType.Exile, hers.Zone);
        Hit(game, ship, game.Bob);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, hers.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoSetsOfCopiedAbilitiesOnOneObjectKeepSeparateLinks(int seats)
    {
        using var game = Table(seats);
        var original = (Permanent)game.Place(game.Alice, Ship);
        var shell = (Permanent)game.Place(game.Bob, "Sol Ring");
        var alice = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        var bob = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        await Store(game, original, game.Alice, alice);
        ShipReady(original);

        using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, shell, original);
        Assert.Equal(0, shell.Counters.Count(CounterType.Charge));
        Assert.False(shell.HasEffectiveKeyword("Flying"));
        ShipReady(shell);
        var stored = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        await Store(game, shell, game.Bob, stored);
        using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, shell, original);
        Hit(game, shell, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, alice.Zone);
        Assert.Equal(ZoneType.Exile, bob.Zone);
        Assert.Equal(ZoneType.Exile, stored.Zone);
        var newLink = game.Place(game.Bob, "Llanowar Elves", ZoneType.Graveyard);
        shell.Untap();
        await Store(game, shell, game.Bob, newLink);
        Hit(game, shell, game.Alice);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, newLink.Zone);
        Assert.Equal(ZoneType.Exile, stored.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OneFiringPerPlayerAndOneEntryForAllEligibleCards(int number)
    {
        using var game = Table(4);
        var ship = (Permanent)game.Place(game.Alice, Ship);
        ShipReady(ship);
        var cards = Enumerable.Range(0, number)
            .Select(_ => game.Place(game.Alice, "Grizzly Bears", ZoneType.Exile)).ToArray();
        foreach (var card in cards) ship.RecordExiledBy(ship.Ref, card);
        var events = game.Record<CardMovedEvent>();
        using (game.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Bob, 3, ship, combat: true);
            DamageFunnel.Deal(game.Players[2], 3, ship, combat: true);
        }
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.All(cards, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        Assert.Equal(number, events.Count(move => move.ToZone == ZoneType.Battlefield));
        if (number > 1) Assert.NotNull(Assert.Single(events.Select(move => move.Simultaneous).Distinct()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsStockAfterCombatAndStationToAttack(bool client)
    {
        using var game = Table(2);
        var ship = (Permanent)game.Place(game.Alice, Ship);
        var you = game.Alice;
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", seed: 1, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        var stored = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        ShipReady(ship);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.SetTurn(you, StepStateType.PostCombatMain);
        var before = Fingerprint();
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(before, Fingerprint());
        Assert.Same(ship, action.Ability.Source);
        Assert.True(await game.ActivateAsync(you, action.Ability));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, stored.Zone);

        ship.Counters.Remove(CounterType.Charge, 1);
        var pilot = (Permanent)game.Place(you, "Llanowar Elves");
        pilot.HasSummoningSickness = true;
        game.SetTurn(you);
        var station = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(Activation(ship, station: true), station.Ability);
        Assert.True(await game.ActivateAsync(you, station.Ability));
        await game.ResolveAsync();
        Assert.True(pilot.IsTapped);
        Assert.Equal(8, ship.Counters.Count(CounterType.Charge));
        ship.Untap();
        Assert.True(AttackRewardPolicy.OnOpenHit(ship, game.Bob) > 0);
        var damage = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(you);
        Assert.Equal(ZoneType.Battlefield, stored.Zone);
        Assert.Equal(3, Assert.Single(damage, hit => hit.SourceCard == ship && hit.TargetPlayer == game.Bob).Amount);

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFrontFaceCreatureReturnsAndACommanderThatLeftExileDoesNot(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander);
        var ship = (Permanent)game.Place(game.Alice, Ship);
        var commander = game.CommandersOf(game.Alice)[0];
        game.Place(game.Alice, commander, ZoneType.Graveyard);
        game.Script(game.Alice).QueueYesNo(true);
        await Store(game, ship, game.Alice, commander);
        Assert.Equal(ZoneType.Command, commander.Zone);

        var delver = (Permanent)game.Place(game.Alice, "Delver of Secrets");
        using (game.Game.EnterScope()) delver.MdfcState!.Transform();
        game.Leave(delver, ZoneType.Graveyard);
        ship.Untap();
        await Store(game, ship, game.Alice, delver);

        var sorcery = game.Place(game.Alice, "Bala Ged Recovery", ZoneType.Graveyard);
        ship.Untap();
        await Store(game, ship, game.Alice, sorcery);

        ShipReady(ship);
        Hit(game, ship, game.Bob);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, delver.Zone);
        Assert.Equal("Delver of Secrets", delver.Name);
        Assert.Equal(ZoneType.Exile, sorcery.Zone);
        Assert.Equal(ZoneType.Command, commander.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCombatHitRowPlaysThroughTheSharedTriggerProduct(int seats)
    {
        using var game = Table(seats);
        var on = new SelfCombatDamageEventGame();
        var then = new LinkedCreatureReturnInstructionGame();
        var head = on.Heads[0];
        var words = LinkedCreatureReturnRow.Words;
        Assert.True(TriggerProductGame.Allowed(head, words));
        Assert.False(TriggerProductGame.Allowed(on.Heads[1], words));
        await TriggerProductGame.Play(game, game.Alice, game.Alice, on, head, then, words);
    }

    [Fact]
    public async Task TheOwnersDepartureLeavesTheThiefsPendingHitIntact()
    {
        using var game = Table(4);
        var ship = (Permanent)game.Place(game.Alice, Ship);
        var kept = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        await Store(game, ship, game.Alice, game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard));
        ShipReady(ship);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(ship, game.Bob));
        Hit(game, ship, game.Carol);
        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();

        Assert.True(game.Alice.HasLost);
        Assert.Equal(ZoneType.Battlefield, kept.Zone);
        Assert.Same(game.Bob, kept.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AHitInAnAdditionalCombatResolvesAndAForkKeepsTheFirstHitsLinks(int seats)
    {
        using var game = Table(seats);
        var ship = (Permanent)game.Place(game.Alice, Ship);
        var stored = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        await Store(game, ship, game.Alice, stored);
        ShipReady(ship);
        using (game.Game.EnterScope())
        {
            EffectDef.GrantKeywords.GrantTo(ship, "Vigilance");
            game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        }

        SandboxGame? fork = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            fork = SandboxGame.From(game.Players, new GameRandom(113),
                _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState);
            Assert.True(fork.State.IsComplete);
            return PriorityAction.Pass;
        });
        var attack = new CombatPlan([new(ship, game.Bob)]);
        game.Script(game.Alice).QueueAttackers(attack);
        game.Script(game.Alice).QueueAttackers(attack);
        var resolved = game.Record<StackObjectResolvedEvent>();
        var moves = game.Record<CardMovedEvent>();
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, resolved.Count(item => item.StackObject is TriggeredAbility trigger && trigger.Source == ship));
        Assert.Single(moves, move => move.Card == stored && move.ToZone == ZoneType.Battlefield);
        Assert.Equal(14, game.Bob.LifeTotal);

        Assert.NotNull(fork);
        var forked = fork.State.CardMap[stored.InstanceId];
        Assert.Equal(ZoneType.Exile, forked.Zone);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Battlefield, forked.Zone);
        Assert.Equal(ZoneType.Battlefield, stored.Zone);
        Assert.NotSame(forked, stored);
    }

    // CR 506.4, 722.2b: one counter fewer before damage takes the ship out of combat; after damage the hit resolves anyway.
    [Theory]
    [InlineData(2, StepStateType.DeclareBlockers)]
    [InlineData(4, StepStateType.CombatDamage)]
    public async Task LosingTheEighthCounterStopsTheHitOnlyBeforeDamage(int seats, StepStateType at)
    {
        using var game = Table(seats);
        var ship = (Permanent)game.Place(game.Alice, Ship);
        var stored = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        await Store(game, ship, game.Alice, stored);
        ShipReady(ship);
        ship.Untap();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(ship, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(at, _ =>
        {
            using (game.Game.EnterScope()) ship.Counters.Remove(CounterType.Charge, 1);
            Assert.False(ship.IsEffectivelyCreature());
            Assert.False(ship.HasEffectiveKeyword("Flying"));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);

        var hit = at == StepStateType.CombatDamage;
        Assert.Equal(hit ? 17 : 20, game.Bob.LifeTotal);
        Assert.Equal(hit ? ZoneType.Battlefield : ZoneType.Exile, stored.Zone);
    }

    // CR 614.12, 722.2b: a ship that enters with its charge counters flies and hits as one that was stationed.
    [Theory]
    [InlineData(2, 7)]
    [InlineData(2, 8)]
    [InlineData(4, 8)]
    public async Task AShipThatEntersChargedHitsOnlyFromEightCounters(int seats, int lands)
    {
        using var game = Table(seats);
        var scott = (Permanent)game.Place(game.Alice, "Chief Montgomery Scott");
        scott.ClearSummoningSickness();
        foreach (var land in new[] { "Forest", "Island", "Mountain", "Plains", "Swamp", "Wastes", "Snow-Covered Forest", "Snow-Covered Island" }.Take(lands))
            game.Place(game.Alice, land);
        var ship = (Permanent)game.Place(game.Alice, Ship, ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(ship);
        game.AddMana(game.Alice, "6");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(scott.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(lands, ship.Counters.Count(CounterType.Charge));
        Assert.Equal(0, ship.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(lands == 8, ship.IsEffectivelyCreature());
        Assert.Equal(lands == 8, ship.HasEffectiveKeyword("Flying"));
        // CR 302.6: only the ship that is a creature has to wait before it taps for its own ability.
        Assert.Equal(lands == 7, await game.ActivateAsync(game.Alice, Activation(ship, station: false)));
        await game.ResolveAsync();
        if (ship.IsTapped) ship.Untap();
        ship.ClearSummoningSickness();
        var stored = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        await Store(game, ship, game.Alice, stored);
        Hit(game, ship, game.Bob);
        await game.ResolveAsync();
        Assert.Equal(lands == 8 ? ZoneType.Battlefield : ZoneType.Exile, stored.Zone);
    }

    private static TestGame Table(int seats) => new(alice: new(Deck: ScenarioKit.Library),
        carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static void Hit(TestGame game, Permanent ship, Player opponent)
    {
        using (game.Game.EnterScope()) DamageFunnel.Deal(opponent, 3, ship, combat: true);
    }

    private static void ShipReady(Permanent ship)
    {
        var needed = 8 - ship.Counters.Count(CounterType.Charge);
        if (needed > 0) ship.Counters.Add(CounterType.Charge, needed);
        ship.ClearSummoningSickness();
    }

    private static async Task Store(TestGame game, Permanent ship, Player you, ICard card)
    {
        game.Script(you).QueueFromPile(card);
        Assert.True(await game.ActivateAsync(you, Activation(ship, station: false)));
        await game.ResolveAsync();
    }

    private static ActivatedAbility Activation(Permanent ship, bool station) =>
        Assert.Single(ship.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef frame && Station.Is(frame) == station);
}
