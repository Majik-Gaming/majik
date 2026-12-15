using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// A rejected answer must never wedge the game. Before the fix
/// <see cref="RemoteAgent.Submit"/> cleared the pending prompt BEFORE
/// validating the command, so any check failing during resolution (unknown
/// instance id, wrong bottom count, trigger-order mismatch, …) threw with the
/// engine still awaiting a prompt that no longer existed. Now: the invalid
/// answer is rejected with a reason, the SAME prompt stays pending (same kinds,
/// same payload, <see cref="RemoteAgent.PromptRequested"/> not re-fired), and a
/// later valid answer resumes the engine. One test per command kind that
/// validates its content.
/// </summary>
public class RejectedAnswerKeepsPromptTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;
    private readonly Dictionary<Guid, ICard> _cards = new();
    private readonly RemoteAgent _agent;
    private int _promptsRaised;

    public RejectedAnswerKeepsPromptTests()
    {
        _agent = new RemoteAgent(
            _alice,
            cardLookup: id => _cards.TryGetValue(id, out var c) ? c : null,
            playerLookup: id => id == _alice.Id ? _alice : id == _bob.Id ? _bob : null);
        _agent.PromptRequested += _ => _promptsRaised++;
    }

    private GameContext Ctx() =>
        new(_alice, new[] { _alice, _bob }, _alice, 2, StepStateType.PreCombatMain, _game.Services.Stack);

    private T Put<T>(T card, Player owner, ZoneType zone) where T : Card
    {
        card.SetOwner(owner);
        card.SetController(owner);
        _game.Place(owner, card, zone);
        _cards[card.InstanceId] = card;
        return card;
    }

    private T Cmd<T>(T command) where T : GameCommand => command with { PlayerId = _alice.Id };

    /// <summary>Submit <paramref name="invalid"/>; assert it is rejected with a
    /// reason matching <paramref name="reason"/> and that the prompt is
    /// untouched; then submit <paramref name="valid"/> and return the result.</summary>
    private async Task<TResult> RejectThenAccept<TResult>(
        Task<TResult> pending, GameCommand invalid, string reason, GameCommand valid)
    {
        _agent.HasPending.Should().BeTrue("precondition: a prompt is pending");
        var kinds = _agent.ExpectedCommandKinds!.ToList();
        var payload = _agent.PendingPayload;
        var raised = _promptsRaised;

        var act = () => _agent.Submit(invalid);

        act.Should().Throw<InvalidOperationException>().WithMessage(reason);
        _agent.HasPending.Should().BeTrue("a rejected answer leaves the prompt pending");
        _agent.ExpectedCommandKinds.Should().Equal(kinds);
        _agent.PendingPayload.Should().BeSameAs(payload);
        _promptsRaised.Should().Be(raised, "the same prompt stays pending; it is not raised again");
        pending.IsCompleted.Should().BeFalse("the engine is still waiting for an answer");

        _agent.Submit(valid);
        // The engine resumes on the thread pool, whenever that gets to it: wait
        // for the answer itself (#4234).
        var answer = await pending.WaitAsync(HangGuard.Bound);
        _agent.HasPending.Should().BeFalse();
        return answer;
    }

    [Fact]
    public async Task PlayLand_UnknownInstance_Rejected_ThenValid()
    {
        var land = Put(new Land("Forest"), _alice, ZoneType.Hand);
        var task = _agent.ChoosePriorityActionAsync(Ctx());

        var action = await RejectThenAccept(task,
            Cmd(new PlayLandCommand(Guid.NewGuid())), "No card found for instance*",
            Cmd(new PlayLandCommand(land.InstanceId)));

        action.Should().BeOfType<PriorityAction.PlayLand>();
    }

    [Fact]
    public async Task CastSpell_UnknownCardOrTarget_Rejected_ThenValid()
    {
        var bolt = Put(new Instant("Lightning Bolt", "{R}"), _alice, ZoneType.Hand);
        var mountain = Put(new Land("Mountain"), _alice, ZoneType.Battlefield); // so the prompt offers the cast
        mountain.AddAbility(new ManaAbility(mountain, _alice, ManaCost.Parse("R")));
        var task = _agent.ChoosePriorityActionAsync(Ctx());

        var action = await RejectThenAccept(task,
            Cmd(new CastSpellCommand(bolt.InstanceId, new[] { Guid.NewGuid() }, null, null)), "No card found for instance*",
            Cmd(new CastSpellCommand(bolt.InstanceId, Array.Empty<Guid>(), null, null)));

        action.Should().BeOfType<PriorityAction.CastSpell>();
    }

    [Fact]
    public async Task ChooseMana_UnknownSource_Rejected_ThenValid()
    {
        var forest = Put(new Land("Forest"), _alice, ZoneType.Battlefield);
        forest.AddAbility(new ManaAbility(forest, _alice, ManaCost.Parse("G")));
        var task = _agent.ChoosePaymentAsync(Ctx(), Majik.TestSupport.TestPayments.Request(_alice, "{G}"));

        var payment = await RejectThenAccept(task,
            Cmd(new ChooseManaCommand(new[] { forest.InstanceId, Guid.NewGuid() })), "No card found for instance*",
            Cmd(new ChooseManaCommand(new[] { forest.InstanceId })));

        Majik.TestSupport.TestPayments.SourcesOf(payment, _alice).Should().ContainSingle();
    }

    [Fact]
    public async Task ActivateManaAbility_WrongColour_Rejected_ThenValid()
    {
        var forest = Put(new Land("Forest"), _alice, ZoneType.Battlefield);
        forest.AddAbility(new ManaAbility(forest, _alice, ManaCost.Parse("G")));
        var task = _agent.ChoosePriorityActionAsync(Ctx());

        var action = await RejectThenAccept(task,
            Cmd(new ActivateManaAbilityCommand(forest.InstanceId, "U")), "*no mana ability producing*",
            Cmd(new ActivateManaAbilityCommand(forest.InstanceId, "G")));

        action.Should().BeOfType<PriorityAction.ActivateManaAbility>();
    }

    [Fact]
    public async Task ActivateAbility_UnknownAbility_Rejected_ThenValid()
    {
        var pinger = Put(new Creature("Prodigal Pyromancer", "{2}{R}", 1, 1), _alice, ZoneType.Battlefield);
        var ping = new ActivatedAbility(pinger, _alice);
        pinger.AddAbility(ping);
        var task = _agent.ChoosePriorityActionAsync(Ctx());

        var action = await RejectThenAccept(task,
            Cmd(new ActivateAbilityCommand(pinger.InstanceId, Guid.NewGuid())), "*not offered*",
            Cmd(new ActivateAbilityCommand(pinger.InstanceId, ping.Id)));

        action.Should().BeOfType<PriorityAction.ActivateAbility>();
    }

    [Fact]
    public async Task ActivateLoyaltyAbility_OpponentsPermanent_Rejected_ThenValid()
    {
        var mine = Put(new Planeswalker("Chandra", "{2}{R}{R}", 4), _alice, ZoneType.Battlefield);
        var plus = new LoyaltyAbility(mine, +1, () => { });
        mine.AddAbility(plus);
        var theirs = Put(new Planeswalker("Jace", "{2}{U}{U}", 3), _bob, ZoneType.Battlefield);
        var theirPlus = new LoyaltyAbility(theirs, +1, () => { });
        theirs.AddAbility(theirPlus);
        var task = _agent.ChoosePriorityActionAsync(Ctx());

        var action = await RejectThenAccept(task,
            Cmd(new ActivateLoyaltyAbilityCommand(theirs.InstanceId, theirPlus.Id)), "*not offered*",
            Cmd(new ActivateLoyaltyAbilityCommand(mine.InstanceId, plus.Id)));

        action.Should().BeOfType<PriorityAction.ActivateLoyaltyAbility>();
    }

    [Fact]
    public async Task OrderTriggers_UnknownMissingOrDuplicatedId_Rejected_ThenValid()
    {
        var bear = Put(new Creature("Bear", "{1}{G}", 2, 2), _alice, ZoneType.Battlefield);
        var a = new TriggeredAbility(bear, _alice, Triggers.OnEnterBattlefieldSelf(bear));
        var b = new TriggeredAbility(bear, _alice, Triggers.OnEnterBattlefieldSelf(bear));
        var task = _agent.OrderTriggersAsync(Ctx(), new ITriggeredAbility[] { a, b });

        FluentActions.Invoking(() => _agent.Submit(Cmd(new OrderTriggersCommand(new[] { a.Id }))))
            .Should().Throw<InvalidOperationException>().WithMessage("*1 chosen, 2 needed*");
        FluentActions.Invoking(() => _agent.Submit(Cmd(new OrderTriggersCommand(new[] { a.Id, a.Id }))))
            .Should().Throw<InvalidOperationException>().WithMessage("*the same option twice*");

        var ordered = await RejectThenAccept(task,
            Cmd(new OrderTriggersCommand(new[] { b.Id, Guid.NewGuid() })), "*unknown stack object*",
            Cmd(new OrderTriggersCommand(new[] { b.Id, a.Id })));

        ordered.Should().Equal(b, a);
    }

    // #4610, CR 603.2 — an ability that triggered twice is ordered twice. Asked
    // through the decisions channel, as in a game, the answer is allowed.
    [Fact]
    public async Task OrderTriggers_OfOneAbilityTriggeredTwice_IsAllowedByTheChannel()
    {
        var bear = Put(new Creature("Bear", "{1}{G}", 2, 2), _alice, ZoneType.Battlefield);
        var twice = new TriggeredAbility(bear, _alice, Triggers.OnEnterBattlefieldSelf(bear));
        var channel = Majik.Core.Decisions.DecisionChannel.OfNoGame();

        var task = channel.Through(_alice, _agent).OrderTriggersAsync(Ctx(), new ITriggeredAbility[] { twice, twice });
        _agent.Submit(Cmd(new OrderTriggersCommand(
            _agent.PendingPayload!.TriggerOptions!.Select(o => o.TriggerId).Reverse().ToList())));

        (await task).Should().Equal(twice, twice);
        channel.IllegalAnswers(Majik.Core.Decisions.SeatKind.Remote).Should().Be(0);
        channel.FallbacksTaken.Should().Be(0);
    }

    [Fact]
    public async Task DeclareAttackers_NonCreatureOrBadDefender_Rejected_ThenValid()
    {
        var bear = Put(new Creature("Bear", "{1}{G}", 2, 2), _alice, ZoneType.Battlefield);
        var land = Put(new Land("Forest"), _alice, ZoneType.Battlefield);
        var task = _agent.DeclareAttackersAsync(Ctx(), new Permanent[] { bear });

        FluentActions.Invoking(() => _agent.Submit(Cmd(new DeclareAttackersCommand(
                new[] { new AttackerDeclarationDto(land.InstanceId, _bob.Id) }))))
            .Should().Throw<InvalidOperationException>().WithMessage("*not an eligible attacker*");

        var plan = await RejectThenAccept(task,
            Cmd(new DeclareAttackersCommand(new[] { new AttackerDeclarationDto(bear.InstanceId, Guid.NewGuid()) })),
            "*must identify a player, planeswalker or battle*",
            Cmd(new DeclareAttackersCommand(new[] { new AttackerDeclarationDto(bear.InstanceId, _bob.Id) })));

        plan.Attackers.Should().ContainSingle();
    }

    [Fact]
    public async Task DeclareBlockers_UnknownAttacker_Rejected_ThenValid()
    {
        var attacker = Put(new Creature("Goblin", "{R}", 1, 1), _bob, ZoneType.Battlefield);
        var wall = Put(new Creature("Wall", "{1}{W}", 0, 4), _alice, ZoneType.Battlefield);
        var task = _agent.DeclareBlockersAsync(Ctx(), new Permanent[] { attacker }, new Permanent[] { wall });

        var plan = await RejectThenAccept(task,
            Cmd(new DeclareBlockersCommand(new[] { new BlockerDeclarationDto(wall.InstanceId, Guid.NewGuid()) })),
            "No card found for instance*",
            Cmd(new DeclareBlockersCommand(new[] { new BlockerDeclarationDto(wall.InstanceId, attacker.InstanceId) })));

        plan.Blockers.Should().ContainSingle();
    }

    [Fact]
    public async Task ChooseSurveil_IncompletePartition_Rejected_ThenValid()
    {
        var top = Put(new Land("Island"), _alice, ZoneType.Library);
        var next = Put(new Land("Swamp"), _alice, ZoneType.Library);
        var task = _agent.ChooseSurveilDecisionAsync(Ctx(), new ICard[] { top, next });

        var decision = await RejectThenAccept(task,
            Cmd(new ChooseSurveilCommand(new[] { top.InstanceId }, Array.Empty<Guid>())), "*1 chosen, 2 needed*",
            Cmd(new ChooseSurveilCommand(new[] { top.InstanceId }, new[] { next.InstanceId })));

        decision.ToGraveyard.Should().Equal(top);
    }

    [Fact]
    public async Task ChooseScry_UnknownCard_Rejected_ThenValid()
    {
        var top = Put(new Land("Island"), _alice, ZoneType.Library);
        var task = _agent.ChooseScryDecisionAsync(Ctx(), new ICard[] { top });

        var decision = await RejectThenAccept(task,
            Cmd(new ChooseScryCommand(new[] { Guid.NewGuid() }, Array.Empty<Guid>())), "*references unknown instance*",
            Cmd(new ChooseScryCommand(Array.Empty<Guid>(), new[] { top.InstanceId })));

        decision.TopOrder.Should().Equal(top);
    }

    [Fact]
    public async Task ChooseLibraryPick_NotACandidate_Rejected_ThenValid()
    {
        var forest = Put(new Land("Forest"), _alice, ZoneType.Library);
        var island = Put(new Land("Island"), _alice, ZoneType.Library);
        var task = _agent.ChooseLibraryPickAsync(Ctx(), new ICard[] { forest }, "a Forest card", optional: true);

        var picked = await RejectThenAccept(task,
            Cmd(new ChooseLibraryPickCommand(island.InstanceId)), "*is not in the offered candidate list*",
            Cmd(new ChooseLibraryPickCommand(forest.InstanceId)));

        picked.Should().BeSameAs(forest);
    }

    [Fact]
    public async Task ChooseCardsToBottom_WrongCountOrNotInHand_Rejected_ThenValid()
    {
        // CR 103.4 — exactly N cards (N = mulligans taken) from hand.
        var a = Put(new Land("Forest"), _alice, ZoneType.Hand);
        var b = Put(new Land("Island"), _alice, ZoneType.Hand);
        var inLibrary = Put(new Land("Swamp"), _alice, ZoneType.Library);
        var task = _agent.ChooseCardsToBottomAsync(Ctx(), new ICard[] { a, b }, countToBottom: 1);

        FluentActions.Invoking(() => _agent.Submit(Cmd(new ChooseCardsToBottomCommand(new[] { a.InstanceId, b.InstanceId }))))
            .Should().Throw<InvalidOperationException>().WithMessage("*chosen, 1 needed*");

        var bottomed = await RejectThenAccept(task,
            Cmd(new ChooseCardsToBottomCommand(new[] { inLibrary.InstanceId })), "*not one of the options*",
            Cmd(new ChooseCardsToBottomCommand(new[] { b.InstanceId })));

        bottomed.Should().Equal(b);
    }

    [Fact]
    public async Task ChooseCardsToBottom_TheSameCardTwice_Rejected_ThenValid()
    {
        // CR 103.5 — N different cards: one card named twice would meet the
        // count and put only one card on the bottom (#4940).
        var a = Put(new Land("Forest"), _alice, ZoneType.Hand);
        var b = Put(new Land("Island"), _alice, ZoneType.Hand);
        var task = _agent.ChooseCardsToBottomAsync(Ctx(), new ICard[] { a, b }, countToBottom: 2);

        var bottomed = await RejectThenAccept(task,
            Cmd(new ChooseCardsToBottomCommand(new[] { a.InstanceId, a.InstanceId })), "*the same option twice*",
            Cmd(new ChooseCardsToBottomCommand(new[] { a.InstanceId, b.InstanceId })));

        bottomed.Should().Equal(a, b);
    }

    [Fact]
    public async Task Choice_WrongKind_Rejected_ThenValid()
    {
        var bear = Put(new Creature("Bear", "{1}{G}", 2, 2), _alice, ZoneType.Battlefield);
        var task = _agent.ChooseAsync(Ctx(), new ChoiceRequest(
            ChoiceKind.PickOne, "Sacrifice a creature", 1, 1, new object[] { bear }));

        var chosen = await RejectThenAccept(task,
            Cmd(new ChoiceCommand("YesNo", Array.Empty<Guid>(), YesNo: true)), "*does not match the pending*",
            Cmd(new ChoiceCommand("PickOne", new[] { bear.InstanceId })));

        chosen.Should().Equal(bear);
    }

    /// <summary>A London mulligan game stopped on Alice's bottom offer, with
    /// every observer of that offer attached BEFORE the game starts, so none of
    /// them can be a late subscriber to it.</summary>
    private sealed class BottomOffer : IDisposable
    {
        private readonly TaskCompletionSource _delivered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly IDisposable _facadeSubscription;
        private int _agentOffers;
        private int _agentPrompts;

        public GameFacade Facade { get; } = GameFacade.Create("Alice", "Bob",
            Enumerable.Range(0, 20).Select(_ => (ICard)new Land("Forest")).ToList(),
            Enumerable.Range(0, 20).Select(_ => (ICard)new Land("Mountain")).ToList());
        public RemoteAgent Alice => Facade.AliceAgent();
        public RemoteAgent Bob => Facade.BobAgent();
        public System.Collections.Concurrent.ConcurrentQueue<Majik.Core.Api.Dtos.PromptDto> FacadePrompts { get; } = new();

        /// <summary>How many times Alice's agent announced a bottom offer to the
        /// observer attached before the start.</summary>
        public int AgentOffers => Volatile.Read(ref _agentOffers);
        public int AgentPrompts => Volatile.Read(ref _agentPrompts);
        public int FacadeOffers => FacadePrompts.Count(p => p.ExpectedKinds.Contains(nameof(ChooseCardsToBottomCommand)));
        public Task Delivered => _delivered.Task.WaitAsync(HangGuard.Bound);

        /// <param name="holdAgentObservers">Make the engine wait, once the facade
        /// has released the submitters and before the agent's own observers are
        /// told, until <see cref="Release"/>: the order in which a submitter
        /// resumes before the agent's observers have the offer.</param>
        public BottomOffer(bool holdAgentObservers)
        {
            _facadeSubscription = Facade.SubscribePrompts(FacadePrompts.Enqueue);
            Alice.PromptRequested += kinds =>
            {
                Interlocked.Increment(ref _agentPrompts);
                if (!kinds.Contains(typeof(ChooseCardsToBottomCommand))) return;
                Interlocked.Increment(ref _agentOffers);
                _delivered.TrySetResult();
            };
            if (!holdAgentObservers) return;
            var facadeSide = Alice.PromptRaised!;
            Alice.PromptRaised = (kinds, payload, accepted) =>
            {
                facadeSide(kinds, payload, accepted);
                if (!kinds.Contains(typeof(ChooseCardsToBottomCommand))) return;
                _held.TrySetResult();
                _release.Task.Wait(HangGuard.Bound);
            };
        }

        /// <summary>The engine reached the point where the submitters are
        /// released and the agent's observers are still to be told.</summary>
        public Task Held => _held.Task.WaitAsync(HangGuard.Bound);
        public void Release() => _release.TrySetResult();

        public void Dispose()
        {
            Release();
            _facadeSubscription.Dispose();
            Facade.Dispose();
        }

        /// <summary>Alice mulligans once; every later mulligan decision keeps,
        /// until Alice is asked to bottom. Reads the pending seat off the agents.</summary>
        public async Task ReachAsync()
        {
            await Facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new Majik.Core.Random.GameRandom(1));
            await Facade.SubmitAsync(new MulliganCommand(Keep: false) { PlayerId = Facade.Alice.Id });
            for (var i = 0; i < 6 && !(Alice.ExpectedCommandKinds?.Contains(typeof(ChooseCardsToBottomCommand)) ?? false); i++)
            {
                var seat = Alice.HasPending ? Facade.Alice : Facade.Bob;
                await Facade.SubmitAsync(new MulliganCommand(Keep: true) { PlayerId = seat.Id });
            }
            Alice.ExpectedCommandKinds.Should().Equal(typeof(ChooseCardsToBottomCommand));
            Bob.HasPending.Should().BeFalse();
        }
    }

    /// <summary>The wrong-count answer is rejected, the one offer stays pending
    /// unchanged and nothing was published again; then a correct answer moves one
    /// card to the library bottom and the game resumes.</summary>
    private static async Task RejectThenResumeAsync(BottomOffer offer, bool rejectBeforeDelivery = false)
    {
        if (!rejectBeforeDelivery) await offer.Delivered;
        var facade = offer.Facade;
        var alice = offer.Alice;
        var kinds = alice.ExpectedCommandKinds!.ToList();
        var payload = alice.PendingPayload;
        var hand = facade.Alice.Zones.Hand.GetCards().ToList();
        var libraryCount = facade.Alice.Zones.Library.GetCards().Count();
        var agentPrompts = offer.AgentPrompts;
        var facadePrompts = offer.FacadePrompts.Count;

        var bad = () => facade.SubmitAsync(new ChooseCardsToBottomCommand(Array.Empty<Guid>()) { PlayerId = facade.Alice.Id });
        await bad.Should().ThrowAsync<InvalidOperationException>().WithMessage("*chosen, 1 needed*");
        alice.HasPending.Should().BeTrue();
        alice.ExpectedCommandKinds.Should().Equal(kinds, "the same prompt is still pending");
        alice.PendingPayload.Should().BeSameAs(payload, "the payload is untouched");
        offer.AgentPrompts.Should().Be(agentPrompts, "rejection must not announce any new prompt");
        offer.FacadePrompts.Count.Should().Be(facadePrompts);

        if (rejectBeforeDelivery) offer.Release();
        await offer.Delivered;
        offer.AgentOffers.Should().Be(1, "the bottom offer was announced to the agent's observers exactly once");
        offer.FacadeOffers.Should().Be(1, "the bottom offer was published to the facade's observers exactly once");

        await facade.SubmitAsync(new ChooseCardsToBottomCommand(new[] { hand[0].InstanceId }) { PlayerId = facade.Alice.Id });
        alice.HasPending.Should().BeFalse();
        offer.Bob.ExpectedCommandKinds.Should().Equal(typeof(MulliganCommand));
        facade.Alice.Zones.Hand.GetCards().Should().HaveCount(hand.Count - 1);
        facade.Alice.Zones.Library.GetCards().Should().HaveCount(libraryCount + 1);
        facade.Alice.Zones.Hand.ContainsCard(hand[0]).Should().BeFalse("CR 103.4 — the chosen card left the hand");
        facade.Alice.Zones.Library.ContainsCard(hand[0]).Should().BeTrue("CR 103.4 — it went to the library bottom");
        facade.Alice.Zones.Library.GetCards().Last().Should().BeSameAs(hand[0], "CR 103.4 — the bottom of the library");
        offer.AgentOffers.Should().Be(1, "answering did not announce another bottom offer");
        offer.FacadeOffers.Should().Be(1, "answering did not publish another bottom offer");
        facade.FullGameTask!.IsFaulted.Should().BeFalse();
    }

    [Fact]
    public async Task FullGame_RejectedBottomCount_DoesNotWedge_ValidAnswerResumes()
    {
        // End-to-end through GameFacade: a London mulligan, then a wrong-count
        // bottom answer. The game must still be waiting on the same prompt and
        // a correct answer must move it on to the opponent's mulligan. The
        // observers were attached before the start (#6140): attaching one to the
        // prompt that is already pending counts that prompt as a second one.
        using var offer = new BottomOffer(holdAgentObservers: false);
        await offer.ReachAsync();
        await RejectThenResumeAsync(offer);
    }

    [Fact]
    public async Task FullGame_RejectedBottomCount_BeforeTheAgentsObserversAreTold_IsStillOneOffer()
    {
        // The other order (#6140): the facade has released the submitter and it
        // has rejected a bad answer before the agent's observers are told of the
        // offer. The offer is still announced once, the rejection did not raise it.
        using var offer = new BottomOffer(holdAgentObservers: true);
        await offer.ReachAsync();
        await offer.Held;
        offer.AgentOffers.Should().Be(0, "precondition: the submitter resumed before the agent's observers were told");
        offer.FacadeOffers.Should().Be(1, "the facade published the offer before it released the submitter");

        await RejectThenResumeAsync(offer, rejectBeforeDelivery: true);
    }

    [Fact]
    public async Task FullGame_AnObserverAttachedAfterTheSubmitterResumed_IsNotToldOfTheOfferItSaw()
    {
        // #6140: a submitter released by the facade sees the bottom offer pending
        // and attaches an observer while the engine is still about to tell the
        // agent's observers. The offer is not announced to it: it saw the offer.
        using var offer = new BottomOffer(holdAgentObservers: true);
        await offer.ReachAsync();
        await offer.Held;
        var late = 0;
        offer.Alice.PromptRequested += _ => Interlocked.Increment(ref late);
        offer.Release();

        await RejectThenResumeAsync(offer);
        late.Should().Be(0, "an observer attached once the offer was pending is never told of that offer");
    }

    [Fact]
    public async Task SubscriptionChangesDuringDeliveryApplyToTheNextPrompt()
    {
        var seen = new List<string>();
        void Original(IReadOnlyList<Type> kinds) => seen.Add("original");
        void ChangeObservers(IReadOnlyList<Type> kinds)
        {
            _agent.PromptRequested -= ChangeObservers;
            _agent.PromptRequested -= Original;
            _agent.PromptRequested += _ => seen.Add("replacement");
        }
        _agent.PromptRequested += ChangeObservers;
        _agent.PromptRequested += Original;

        var first = _agent.ChooseMulliganAsync(Ctx(), [], 0);
        seen.Should().Equal("original");
        _agent.Submit(Cmd(new MulliganCommand(Keep: false)));
        await first.WaitAsync(HangGuard.Bound);

        var second = _agent.ChooseMulliganAsync(Ctx(), [], 1);
        seen.Should().Equal("original", "replacement");
        _agent.Submit(Cmd(new MulliganCommand(Keep: true)));
        await second.WaitAsync(HangGuard.Bound);
    }

    [Fact]
    public void AnObserverAttachedWhileThePromptIsBeingRaised_IsNotToldOfIt()
    {
        // The same contract on the bare agent: the callback the facade installs
        // releases submitters, and one of them can attach an observer in it.
        var late = 0;
        var early = 0;
        _agent.PromptRequested += _ => early++;
        _agent.PromptRaised = (_, _, _) => _agent.PromptRequested += _ => late++;
        var a = Put(new Land("Forest"), _alice, ZoneType.Hand);
        var b = Put(new Land("Island"), _alice, ZoneType.Hand);

        _ = _agent.ChooseCardsToBottomAsync(Ctx(), new ICard[] { a, b }, countToBottom: 1);

        early.Should().Be(1, "the observer present when the prompt was raised was told");
        late.Should().Be(0, "an observer attached while the prompt was being raised was not");
        _promptsRaised.Should().Be(1);
    }
}
