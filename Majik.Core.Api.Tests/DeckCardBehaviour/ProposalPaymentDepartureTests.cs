using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class ProposalPaymentDepartureTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ADepartedManaSourceRefreshesOnlyTheUnpaidProposal(bool activation, bool canStillPay)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(5723));
        using var diagnostics = EngineDiagnostics.Collect();
        var table = Create(activation, canStillPay, out var action, out var lostSource);
        using var facade = table.Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var losses = new List<PlayerLostEvent>();
        var reversed = 0;
        var activated = 0;
        facade.EventBus.Subscribe<PlayerLostEvent>(losses.Add);
        facade.EventBus.Subscribe<CastReversedEvent>(_ => reversed++);
        facade.EventBus.Subscribe<ActivationReversedEvent>(_ => reversed++);
        facade.EventBus.Subscribe<AbilityActivatedEvent>(_ => activated++);

        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(5723));
        var usedAction = false;
        while (true)
        {
            var prompt = await Next(prompts.Reader);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) break;
            if (!usedAction && prompt.PlayerId == table.Alice.Id && prompt.ExpectedKinds.Contains(action.GetType().Name))
            {
                usedAction = true;
                await Submit(facade, prompt, action);
            }
            else
                await Submit(facade, prompt, Answer(facade, prompt));
        }

        var leaving = facade.ConcedeAsync(table.Bob.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => facade.SubmitAsync(
            new ChooseManaCommand([lostSource.InstanceId]) { PlayerId = table.Alice.Id })).WaitAsync(HangGuard.Bound);
        await leaving.WaitAsync(HangGuard.Bound);
        var next = await Next(prompts.Reader);
        losses.Should().ContainSingle(e => e.Player == table.Bob);
        facade.Log.Actions.Count(a => a.Command is LoggedDeparture).Should().Be(1);
        facade.Log.Actions.Should().NotContain(a => a.Command is ChooseManaCommand);
        lostSource.HasLeftTheGame.Should().BeTrue();
        if (canStillPay)
        {
            next.ExpectedKinds.Should().Contain(nameof(ChooseManaCommand));
            await Submit(facade, next, new ChooseManaCommand([]));
        }
        else
        {
            next.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
            facade.Game.Services.Stack.GetAll().Should().BeEmpty();
            if (!activation)
                table.Alice.Zones.Hand.CardsView.Should().Contain(c => c.Name == "Llanowar Elves");
            await Submit(facade, next, new PassPriorityCommand());
        }

        await Finish(facade, prompts.Reader);
        reversed.Should().Be(canStillPay ? 0 : 1);
        activated.Should().Be(activation && canStillPay ? 1 : 0);
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
        if (canStillPay && !activation)
            table.Alice.Zones.Battlefield.CardsView.Should().Contain(c => c.Name == "Llanowar Elves");
        diagnostics.Faults.Should().BeEmpty();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Create(activation, canStillPay, out _, out _).Facade)
            .WaitAsync(HangGuard.Bound);
        replay.Game.Departures.Should().ContainSingle();
        StateOf(replay).Should().Be(StateOf(facade));
    }

    [Fact]
    public async Task ADepartureAfterTheManaSacrificeAnswerRechecksTheTargetBeforeActivating()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(5723));
        static LiveTable CreateTable() => LiveTable.Create(
            new Seat(Hand: ["Duress"], Battlefield: ["Phyrexian Tower", "Grizzly Bears", "Hill Giant"]),
            new Seat(), new Seat());
        var table = CreateTable();
        using var facade = table.Facade;
        var duress = table.In(table.Alice, ZoneType.Hand, "Duress");
        var tower = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Phyrexian Tower");
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(5723));
        var cast = false;
        PromptDto sacrifice;
        while (true)
        {
            var prompt = await Next(prompts.Reader);
            if (prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)))
            {
                sacrifice = prompt;
                break;
            }
            if (!cast && prompt.PlayerId == table.Alice.Id && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand)))
            {
                cast = true;
                await Submit(facade, prompt, LiveTable.Cast(duress));
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                await Submit(facade, prompt, new ChooseTargetsCommand([table.Bob.Id]));
            else if (prompt.ManaPayment is not null)
                await Submit(facade, prompt, new ChooseManaCommand([tower.InstanceId]));
            else
                await Submit(facade, prompt, Answer(facade, prompt));
        }
        var remote = facade.RemoteAgentOf(table.Alice.Id);
        Task? leaving = null;
        var reversals = 0;
        facade.EventBus.Subscribe<CastReversedEvent>(_ => reversals++);
        remote.BeforeAnswerPickupForTest = () =>
        {
            remote.BeforeAnswerPickupForTest = null;
            leaving = facade.ConcedeAsync(table.Bob.Id);
            return Task.CompletedTask;
        };

        var pick = sacrifice.ChoiceOptions?.First().Id ?? sacrifice.Candidates!.First().InstanceId;
        await Submit(facade, sacrifice, new ChoiceCommand(sacrifice.ChoiceView!.Kind, [pick]));
        var next = await Next(prompts.Reader);
        await leaving!.WaitAsync(HangGuard.Bound);
        next.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
        facade.Log.Actions.Count(a => a.Command is ChooseManaCommand).Should().Be(1);
        facade.Log.Actions.Count(a => a.Command is ChoiceCommand).Should().Be(1);
        reversals.Should().Be(1);
        duress.Zone.Should().Be(ZoneType.Hand);
        tower.IsTapped.Should().BeFalse();
        table.Alice.Zones.Battlefield.CardsView.Should().HaveCount(3);
        await Submit(facade, next, new PassPriorityCommand());
        await Finish(facade, prompts.Reader);
        using var replay = await GameFacade.FromSnapshot(facade.SaveSnapshot(), () => CreateTable().Facade)
            .WaitAsync(HangGuard.Bound);
        StateOf(replay).Should().Be(StateOf(facade));
    }

    [Fact]
    public async Task TheLockedSpellPriceSurvivesTheCostModifiersDeparture()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain", "Wastes", "Wastes", "Wastes"]),
            new Seat(Battlefield: ["Defense Grid"]), new Seat());
        using var facade = table.Facade;
        var bolt = table.In(table.Alice, ZoneType.Hand, "Lightning Bolt");
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var cast = false;
        await facade.StartFullGameAsync(firstPlayerSlot: 2, maxTurns: 1, rng: new GameRandom(5723));
        while (true)
        {
            var prompt = await Next(prompts.Reader);
            if (prompt.ManaPayment is { } payment)
            {
                payment.TotalCost.Should().Be("{3}{R}");
                break;
            }
            if (!cast && prompt.PlayerId == table.Alice.Id && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand)))
            {
                cast = true;
                await Submit(facade, prompt, LiveTable.Cast(bolt));
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                await Submit(facade, prompt, new ChooseTargetsCommand([table.Carol.Id]));
            else
                await Submit(facade, prompt, Answer(facade, prompt));
        }
        await facade.ConcedeAsync(table.Bob.Id).WaitAsync(HangGuard.Bound);
        var fresh = await Next(prompts.Reader);
        fresh.ManaPayment!.TotalCost.Should().Be("{3}{R}");
        await Submit(facade, fresh, new ChooseManaCommand([]));
        await Finish(facade, prompts.Reader);
        table.Carol.LifeTotal.Should().Be(17);
        facade.Log.Actions.Count(a => a.Command is ChooseManaCommand).Should().Be(1);
    }

    [Fact]
    public async Task AnUnfinishedGiftOfferLosesTheDepartedRecipient()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Into the Flood Maw"], Battlefield: ["Island"]),
            new Seat(), new Seat(Battlefield: ["Grizzly Bears"]));
        using var facade = t.Facade;
        var card = t.In(t.Alice, ZoneType.Hand, "Into the Flood Maw");
        var bear = t.In(t.Carol, ZoneType.Battlefield, "Grizzly Bears");
        Task? departure = null;
        t.CancelPrompt = p =>
        {
            if (departure is not null || p.ChoiceOptions?.Any(option => option.Label == t.Bob.Name) != true) return false;
            departure = facade.ConcedeAsync(t.Bob.Id);
            return true;
        };
        t.ChoiceAnswer = p => new ChoiceCommand(p.ChoiceView!.Kind, []);
        await t.RunAsync(t.InMain(() => LiveTable.Cast(card))).WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);
        t.Problems.Should().BeEmpty();
        t.Prompts.Where(p => p.ChoiceView is not null).Last().ChoiceOptions!.Select(option => option.Label)
            .Should().Equal(t.Carol.Name);
        bear.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData("Hill Giant", 1, 17)]
    [InlineData("Glory-Bound Initiate", 2, 16)]
    public async Task ARefreshedAttackPaymentKeepsTheLockedTollAndItsAcceptedConsent(
        string name, int choices, int remainingLife)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [name, "Wastes", "Wastes"]),
            new Seat(Battlefield: ["Propaganda"]), new Seat());
        using var facade = table.Facade;
        var attacker = table.In(table.Alice, ZoneType.Battlefield, name);
        var prison = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Propaganda");
        facade.Game.Services.Effects.Register(ControlEffects.Gain(prison, table.Carol));
        table.AttackAnswer = _ => new([new(attacker.InstanceId, table.Carol.Id)]);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.ManaPayment is null) return false;
            departure = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };
        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        table.Prompts.Where(p => p.ManaPayment is not null).Select(p => p.ManaPayment!.TotalCost)
            .Should().Equal("{2}", "{2}");
        facade.Log.Actions.Count(a => a.Command is ChooseYesNoCommand).Should().Be(choices);
        facade.Log.Actions.Count(a => a.Command is ChooseManaCommand).Should().Be(1);
        table.Carol.LifeTotal.Should().Be(remainingLife);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APreviouslyPaidBlockKeepsItsPaymentOnlyIfItCanStillBeDeclared(bool attackerLeaves)
    {
        var t = LiveTable.Create(new Seat(Battlefield: attackerLeaves ? ["Hill Giant"] : ["Hill Giant", "Raging Goblin"]),
            new Seat(Battlefield: ["Grizzly Bears", "Forest"]), new Seat(Battlefield: ["Grizzly Bears"]),
            new Seat(Battlefield: attackerLeaves ? ["Raging Goblin"] : []));
        using var facade = t.Facade;
        var dan = facade.Seats[3];
        var goblin = (Permanent)t.In(attackerLeaves ? dan : t.Alice, ZoneType.Battlefield, "Raging Goblin");
        if (attackerLeaves) facade.Game.Services.Effects.Register(ControlEffects.Gain(goblin, t.Alice));
        var giant = t.In(t.Alice, ZoneType.Battlefield, "Hill Giant");
        var bear = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var land = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Forest");
        facade.Game.Services.AttackRestrictions.Register(BlockCost.PerBlocker(p => p == bear ? 1 : 0));
        t.AttackAnswer = _ => new([new(goblin.InstanceId, t.Bob.Id), new(giant.InstanceId, t.Carol.Id)]);
        t.Blocks.Add((bear.InstanceId, goblin.InstanceId));
        Task? departure = null;
        var blocked = 0;
        facade.EventBus.Subscribe<CreatureBlocksEvent>(_ => blocked++);
        t.CancelPrompt = p =>
        {
            if (departure is not null || p.PlayerId != t.Carol.Id || p.BlockOptions is null) return false;
            departure = facade.ConcedeAsync(dan.Id);
            return true;
        };

        await t.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);
        t.Problems.Should().BeEmpty();
        land.IsTapped.Should().Be(!attackerLeaves);
        blocked.Should().Be(attackerLeaves ? 0 : 1);
        facade.Log.Actions.Count(e => e.Command is ChooseManaCommand).Should().Be(1);
    }

    private static LiveTable Create(bool activation, bool canStillPay, out GameCommand action, out Permanent lostSource)
    {
        var table = LiveTable.Create(
            new Seat(Hand: activation ? [] : ["Llanowar Elves"],
                Battlefield: canStillPay ? ["Grizzly Bears", "Forest"] : ["Grizzly Bears"]),
            new Seat(Battlefield: ["Forest"]), new Seat());
        lostSource = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Forest");
        table.Facade.Game.Services.Effects.Register(ControlEffects.Gain(lostSource, table.Alice));
        if (activation)
        {
            var bear = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
            var ability = new ActivatedAbility(bear, table.Alice, costs: [new ManaCostCost("{G}")]);
            bear.AddAbility(ability);
            action = new ActivateAbilityCommand(bear.InstanceId, ability.Id);
        }
        else
        {
            action = LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Llanowar Elves"));
        }
        return table;
    }

    private static string StateOf(GameFacade facade) =>
        System.Text.RegularExpressions.Regex.Replace(
            StateFingerprint.Of(facade.Seats, facade.Game.Services.Stack, facade.Game.Services.Triggers.PendingCount),
            "#[0-9a-f]{6}(?![0-9a-f])", "#");

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task Finish(GameFacade facade, ChannelReader<PromptDto> prompts)
    {
        var run = facade.FullGameTask!;
        while (!run.IsCompleted)
        {
            var ready = prompts.WaitToReadAsync().AsTask();
            if (await Task.WhenAny(run, ready).WaitAsync(HangGuard.Bound) == run) break;
            var prompt = await Next(prompts);
            await Submit(facade, prompt, Answer(facade, prompt));
        }
        await run.WaitAsync(HangGuard.Bound);
    }

    private static GameCommand Answer(GameFacade facade, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
            ? new DeclareAttackersCommand([])
            : SnapshotReplayTests.NextCommand(facade, prompt);

    private static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
        facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
