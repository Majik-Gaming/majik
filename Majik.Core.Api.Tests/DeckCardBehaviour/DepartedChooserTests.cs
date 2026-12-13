using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class DepartedChooserTests
{
    [Theory]
    [InlineData("before consent")]
    [InlineData("during consent")]
    [InlineData("during payment")]
    public async Task TheDepartedPayersCostIsUnpaid(string when)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]),
            new Seat(Battlefield: ["Plains"]), new Seat());
        using var facade = table.Facade;
        bool? paid = null;
        bool lostWhenPaymentEnded = false;
        table.YesNoAnswer = true;
        var departures = new List<Task>();
        var losses = new List<PlayerLostEvent>();
        facade.EventBus.Subscribe<PlayerLostEvent>(losses.Add);
        Delay(table, async rc =>
        {
            paid = await ResolutionPayment.TryPayAsync(
                PaymentOffer.LoseUnless(table.Bob, ManaCost.Zero.AddGenericCost(1), rc.SourceCard), rc);
            lostWhenPaymentEnded = table.Bob.HasLost;
        });
        table.CancelPrompt = prompt =>
        {
            if (departures.Count > 0) return false;
            var leave = when switch
            {
                "before consent" => prompt.LegalActions is not null,
                "during consent" => prompt.YesNoView is not null,
                _ => prompt.ManaPayment is not null,
            };
            if (leave) departures.Add(facade.ConcedeAsync(table.Bob.Id));
            return leave;
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await Task.WhenAll(departures).WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        paid.Should().BeFalse();
        losses.Should().ContainSingle(loss => loss.Player == table.Bob);
        lostWhenPaymentEnded.Should().BeTrue();
        table.Prompts.Count(p => p.YesNoView is not null).Should().Be(when == "before consent" ? 0 : 1);
        facade.Log.Actions.Count(a => a.Command is ChooseYesNoCommand).Should().Be(when == "during payment" ? 1 : 0);
        facade.Log.Actions.Should().NotContain(a => a.Command is ChooseManaCommand);
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheObjectsControllerChoosesWhoSeparatesThePiles(bool leaveDuringDelegation)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]),
            new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var cards = table.Alice.Zones.Battlefield.GetCards().ToArray();
        var dan = facade.Seats[3];
        var departures = new List<Task>();
        var losses = new List<PlayerLostEvent>();
        facade.EventBus.Subscribe<PlayerLostEvent>(losses.Add);
        var splitting = new List<Guid>();
        var selecting = new List<Guid>();
        var answered = new List<(Player Decider, Player? View, Player? Subject)>();
        facade.Game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is Separate split)
                answered.Add((split.For, split.Context.View?.Self, split.Context.Chooser));
        };
        ICard? picked = null;
        Delay(table, async rc =>
        {
            var answer = await rc.TwoPilesAsync(table.Bob, cards, BotIntent.None, opponentChooses: true);
            picked = answer?.Kept.Single();
        });
        table.CancelPrompt = p =>
        {
            if (p.ChoiceView?.Kind == "SplitIntoPiles")
            {
                splitting.Add(p.PlayerId);
                if (p.PlayerId == table.Bob.Id)
                {
                    departures.Add(facade.ConcedeAsync(table.Bob.Id));
                    return true;
                }
            }
            if (p.ChoiceView?.Kind == "PickOne" && p.ChoiceOptions?.Any(o => o.Id == dan.Id) == true)
            {
                selecting.Add(p.PlayerId);
                if (leaveDuringDelegation && selecting.Count == 1)
                {
                    departures.Add(facade.ConcedeAsync(table.Carol.Id));
                    return true;
                }
            }
            return false;
        };
        table.ChoiceAnswer = p => p.ChoiceView?.Kind switch
        {
            "SplitIntoPiles" => new ChoiceCommand("SplitIntoPiles", [cards[1].InstanceId]),
            "PickOne" when p.ChoiceOptions?.Any(o => o.Id == dan.Id) == true =>
                new ChoiceCommand("PickOne", [dan.Id]),
            _ => null,
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await Task.WhenAll(departures).WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        splitting.Should().Equal(table.Bob.Id, dan.Id);
        selecting.Should().OnlyContain(id => id == table.Alice.Id).And.NotBeEmpty();
        picked.Should().BeSameAs(cards[1]);
        answered.Should().Equal((dan, dan, table.Bob));
        losses.Select(e => e.Player).Should().Equal(leaveDuringDelegation
            ? [table.Bob, table.Carol] : [table.Bob]);
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
    }

    [Fact]
    public async Task ARequiredRuleChoiceGoesToTheNextLiveSeat()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]), new Seat(), new Seat());
        using var facade = table.Facade;
        var channel = facade.Game.Services.Decisions;
        var choices = new List<Guid>();
        Task? departure = null;
        bool? answer = null;
        table.YesNoAnswer = true;
        Delay(table, async rc =>
        {
            answer = await channel.Ask(new YesNo(table.Bob, new DecisionContext(DecisionReason.May, "Choose for the rule")
            {
                View = rc.Game?.AsSeenBy(table.Bob),
                Origin = ChoiceOrigin.Rule,
            }), rc.Ct);
        });
        table.CancelPrompt = p =>
        {
            if (p.YesNoView is null) return false;
            choices.Add(p.PlayerId);
            if (departure is not null) return false;
            departure = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        choices.Should().Equal(table.Bob.Id, table.Carol.Id);
        answer.Should().BeTrue();
        facade.Game.Departures.Should().ContainSingle();
        channel.FallbacksTaken.Should().Be(0);
    }

    [Fact]
    public async Task AFormerControllerNoLongerAnswersThroughACachedRoute()
    {
        var table = LiveTable.Create(new Seat(), new Seat(), new Seat(Battlefield: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var channel = facade.Game.Services.Decisions;
        var control = facade.Game.Services.ControlPlayers;
        var choices = new List<Guid>();
        Task? departure = null;
        table.YesNoAnswer = true;
        var accepted = false;
        facade.Game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(
            table.In(table.Carol, ZoneType.Battlefield, "Grizzly Bears"), table.Carol,
            Triggers.OnStepBegin(table.Alice, StepStateType.End), About.NoObject,
            effects: [new Effect("Cached controlled-seat choice", async rc =>
            {
                control.GrantControl(table.Alice, table.Bob);
                control.ConsumeControlFor(table.Bob, out _);
                var cached = channel.AgentOf(table.Bob)!;
                await channel.Ask(new YesNo(table.Bob,
                    rc.ForObject(new DecisionContext(DecisionReason.May, "First choice")
                    {
                        View = rc.Game?.AsSeenBy(table.Bob),
                    })), rc.Ct);
                accepted = await cached.ChooseYesNoAsync(rc.Game?.AsSeenBy(table.Bob), "Second choice", null, rc.Ct);
            })]));
        table.CancelPrompt = p =>
        {
            if (p.YesNoView is null) return false;
            choices.Add(p.PlayerId);
            if (departure is not null) return false;
            departure = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        accepted.Should().BeTrue();
        choices.Should().Equal(table.Alice.Id, table.Bob.Id, table.Bob.Id);
        facade.Game.Departures.Should().ContainSingle();
        channel.FallbacksTaken.Should().Be(0);
    }

    [Fact]
    public async Task AnEachPlayerInstructionSkipsTheDepartedParticipant()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]),
            new Seat(Hand: ["Memnite"]), new Seat(Hand: ["Lightning Bolt"]));
        using var facade = table.Facade;
        Task? departure = null;
        var offered = new List<Guid>();
        Delay(table, async rc => await EachPlayer.DiscardAsync(rc, [table.Bob, table.Carol]));
        table.CancelPrompt = p =>
        {
            if (p.ChoiceView is null) return false;
            offered.Add(p.PlayerId);
            if (departure is not null) return false;
            departure = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        offered.Should().Equal(table.Bob.Id, table.Carol.Id);
        table.Carol.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.Name == "Lightning Bolt");
        facade.Log.Actions.Count(a => a.Command is ChoiceCommand).Should().Be(1);
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOpponentPickEndsWhenTheCardsLeaveWithTheirOwner(bool duringOpponentSelection)
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: ["Tasigur, the Golden Fang", "Island", "Island", "Island", "Island"],
                Graveyard: ["Memnite", "Lightning Bolt"]), new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var tasigur = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Tasigur, the Golden Fang");
        var ability = tasigur.EffectiveAbilities.OfType<IActivatedAbility>().Single();
        Task? departure = null;
        var offers = new List<Guid>();
        table.CancelPrompt = p =>
        {
            if (p.ChoiceView is null) return false;
            offers.Add(p.PlayerId);
            if (departure is not null || duringOpponentSelection != (p.PlayerCandidates is { Count: > 0 })) return false;
            departure = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        table.PreferTargets.Add(table.Bob.Id);
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(tasigur.InstanceId, ability.Id)))
            .WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        offers.Should().Equal(duringOpponentSelection ? [table.Alice.Id] : [table.Alice.Id, table.Bob.Id]);
        facade.Game.Departures.Should().ContainSingle();
        table.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
    }

    [Fact]
    public async Task TasigursOpponentCanLeaveWhileChoosingTheCard()
    {
        static LiveTable Setup() => LiveTable.Create(
            new Seat(Battlefield: ["Tasigur, the Golden Fang", "Island", "Island", "Island", "Island"],
                Graveyard: ["Memnite", "Lightning Bolt"]),
            new Seat(), new Seat(), new Seat());

        var table = Setup();
        using var facade = table.Facade;
        var dan = facade.Seats[3];
        var tasigur = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Tasigur, the Golden Fang");
        var bolt = table.In(table.Alice, ZoneType.Graveyard, "Lightning Bolt");
        var ability = tasigur.EffectiveAbilities.OfType<IActivatedAbility>().Single();
        var cardOffers = new List<Guid>();
        var sent = false;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        using var timeout = new CancellationTokenSource(HangGuard.Bound);
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(5739), ct: timeout.Token);
        var run = facade.FullGameTask!;
        while (!run.IsCompleted)
        {
            var read = prompts.Reader.ReadAsync(timeout.Token).AsTask();
            if (await Task.WhenAny(read, run) == run) break;
            var prompt = await read;
            GameCommand answer;
            if (prompt.ChoiceView is { } choice)
            {
                var options = prompt.ChoiceOptions!;
                if (prompt.Label?.StartsWith("Tasigur: choose a nonland card", StringComparison.Ordinal) == true)
                {
                    cardOffers.Add(prompt.PlayerId);
                    if (prompt.PlayerId == table.Bob.Id)
                    {
                        await facade.ConcedeAsync(table.Bob.Id).WaitAsync(timeout.Token);
                        continue;
                    }
                    answer = new ChoiceCommand(choice.Kind, [bolt.InstanceId]);
                }
                else if (prompt.PlayerCandidates is { Count: > 0 })
                {
                    var opponent = options.Any(o => o.Id == table.Bob.Id) ? table.Bob : dan;
                    answer = new ChoiceCommand(choice.Kind, [opponent.Id]);
                }
                else
                    answer = new ChoiceCommand(choice.Kind,
                        options.Where(o => o.Id != bolt.InstanceId).Take(choice.Min).Select(o => o.Id).ToList());
            }
            else if (!sent && prompt.PlayerId == table.Alice.Id
                && prompt.ExpectedKinds.Contains(nameof(ActivateAbilityCommand)))
            {
                sent = true;
                answer = new ActivateAbilityCommand(tasigur.InstanceId, ability.Id);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(MulliganCommand)))
                answer = new MulliganCommand(Keep: true);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                answer = new ChooseManaCommand([]);
            else if (prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)))
                answer = new DeclareAttackersCommand([]);
            else
                answer = new PassPriorityCommand();

            await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(timeout.Token);
        }
        await run.WaitAsync(timeout.Token);
        cardOffers.Should().Equal(table.Bob.Id, dan.Id);
        bolt.Zone.Should().Be(ZoneType.Hand);
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);

        using var replay = await GameFacade.FromSnapshot(facade.SaveSnapshot(), () => Setup().Facade)
            .WaitAsync(HangGuard.Bound);
        static string StateOf(GameFacade game) => Regex.Replace(StateFingerprint.Of(game.Seats,
            game.Game.Services.Stack, game.Game.Services.Triggers.PendingCount), "#[0-9a-f]{6}", "");
        StateOf(replay).Should().Be(StateOf(facade));
        replay.Game.Departures.Select(d => (d.Player.Name, d.Reason, d.Turn))
            .Should().Equal(facade.Game.Departures.Select(d => (d.Player.Name, d.Reason, d.Turn)));
    }

    [Fact]
    public async Task TheNextSeatSelectsADelegateWhenTheResolvingObjectsControllerLeaves()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]), new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var dan = facade.Seats[3];
        var source = ((Card)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears")).Ref;
        ObjectSnapshot? lastKnown = null;
        var choices = new List<Guid>();
        Guid? selecting = null;
        bool? answer = null;
        Task? departure = null;
        table.YesNoAnswer = true;
        Delay(table, async rc =>
        {
            answer = await rc.Decisions.Ask(new YesNo(rc.Controller,
                rc.ForObject(new DecisionContext(DecisionReason.May, "Choose for the resolving object")
                {
                    View = rc.Game,
                })), rc.Ct);
            lastKnown = facade.Game.LastKnown(source);
        });
        table.CancelPrompt = p =>
        {
            if (p.YesNoView is null) return false;
            choices.Add(p.PlayerId);
            if (departure is not null) return false;
            departure = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };
        table.ChoiceAnswer = p =>
        {
            selecting = p.PlayerId;
            return new ChoiceCommand(p.ChoiceView!.Kind, [dan.Id]);
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        selecting.Should().Be(table.Bob.Id);
        lastKnown.Should().NotBeNull();
        lastKnown!.Controller.Should().BeSameAs(table.Alice);
        lastKnown.Power.Should().Be(2);
        choices.Should().Equal(table.Alice.Id, dan.Id);
        answer.Should().BeTrue();
        facade.Game.Departures.Should().ContainSingle();
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
    }

    private static void Delay(LiveTable table, Func<ResolutionContext, ValueTask> resolve)
    {
        var source = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.Facade.Game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(
            source, table.Alice, Triggers.OnStepBegin(table.Alice, StepStateType.End), About.NoObject,
            effects: [new Effect("Delayed choice", resolve)]));
    }
}
