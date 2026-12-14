using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5824 (step 3 of #3696, closes #4454) — a copy of a game, what the bot's
/// search plays, has the game's per-game rule registries: activation locks
/// (CR 602.5), attack costs (CR 508.1h), flash grants and permissions to play
/// from another zone (CR 601.3, 702.8a), player hexproof (CR 702.11), untap and
/// skip-draw restrictions (CR 502.3, 504.1) and owed combat phases (CR 500.8).
/// What leaves or enters in the copy lifts or adds its own entry there only.
/// Three seats throughout.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CopyRegistriesInAGameTests : IDisposable
{
    private readonly TestGame _game = new(
        alice: new(Deck: [.. Enumerable.Repeat("Island", 10)]),
        bob: new(Deck: [.. Enumerable.Repeat("Island", 10)]),
        carol: new(Deck: [.. Enumerable.Repeat("Island", 10)]));

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    public void Dispose() => _game.Dispose();

    // ---- activation locks (CR 602.5) ----

    [Theory]
    [InlineData("Stony Silence")]
    [InlineData("Collector Ouphe")]
    public async Task Rule602_5_AnArtifactLockStandsInTheCopyUntilItLeavesThere(string name)
    {
        var locker = _game.Place(Alice, name);
        var stone = _game.Place(Bob, "Mind Stone");
        _game.Place(Bob, "Wastes");
        _game.SetTurn(Bob);
        var live = LiveOffer(Bob);
        live.Should().NotContain(line => line.Contains(stone.InstanceId.ToString()));
        using var copy = new Copy(_game, Bob);

        copy.Offer(Bob).Should().Equal(live);
        using (var nested = copy.Fork(Bob)) nested.Offer(Bob).Should().Equal(live);

        await copy.MoveAsync(locker, ZoneType.Graveyard);

        copy.Offer(Bob).Should().Contain(line => line.Contains(stone.InstanceId.ToString()));
        LiveOffer(Bob).Should().Equal(live, "the game copied still has the lock");
    }

    // Regression guard: passes without #5824 (the copied card's battlefield entry is step 1's).
    [Theory]
    [InlineData("Stony Silence")]
    [InlineData("Collector Ouphe")]
    public async Task Rule602_5_AnArtifactLockEnteringInTheCopyLocksThereOnly(string name)
    {
        var locker = _game.Place(Alice, name, ZoneType.Hand);
        var stone = _game.Place(Bob, "Mind Stone");
        _game.Place(Bob, "Wastes");
        _game.SetTurn(Bob);
        var live = LiveOffer(Bob);
        live.Should().Contain(line => line.Contains(stone.InstanceId.ToString()));
        using var copy = new Copy(_game, Bob);

        await copy.MoveAsync(locker, ZoneType.Battlefield);

        copy.Offer(Bob).Should().NotContain(line => line.Contains(stone.InstanceId.ToString()));
        LiveOffer(Bob).Should().Equal(live);
    }

    [Fact]
    public async Task Rule602_5_PithingNeedleLeavingInTheCopyLiftsItsNamedLockThereOnly()
    {
        var druid = _game.Place(Bob, "Devoted Druid");
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueCardName("Devoted Druid");
        var needle = await _game.EnterAsync(Alice, "Pithing Needle");
        _game.SetTurn(Bob);
        var live = LiveOffer(Bob);
        live.Should().NotContain(line => line.StartsWith("Activated " + druid.InstanceId, StringComparison.Ordinal));
        using var copy = new Copy(_game, Bob);

        copy.Offer(Bob).Should().Equal(live);
        await copy.MoveAsync(needle, ZoneType.Graveyard);

        copy.Offer(Bob).Should().Contain(line => line.StartsWith("Activated " + druid.InstanceId, StringComparison.Ordinal));
        LiveOffer(Bob).Should().Equal(live);
    }

    // ---- attack costs (CR 508.1h) ----

    [Fact]
    public async Task Rule508_1h_EachAttackerPaysTheTaxOfTheDefenderItAttacksInTheCopy()
    {
        _game.Place(Alice, "Propaganda");
        _game.Place(Carol, "Ghostly Prison");
        var bears = (Permanent)_game.Place(Bob, "Grizzly Bears");
        var giant = (Permanent)_game.Place(Bob, "Hill Giant");
        for (var i = 0; i < 4; i++) _game.Place(Bob, "Wastes");
        _game.SetTurn(Bob);
        using var copy = new Copy(_game, Bob);
        copy.Script(Bob).QueueAttackers(new CombatPlan([
            new AttackerDeclaration(copy.Of(bears), copy.For(Alice)),
            new AttackerDeclaration(copy.Of(giant), copy.For(Carol))]));
        copy.Script(Bob).QueueYesNo(true);

        await copy.Sandbox.ResumeAsync(PhaseStateType.Combat, copy.For(Bob), turnNumber: 1, maxTurns: 1);

        copy.For(Alice).LifeTotal.Should().Be(18);
        copy.For(Carol).LifeTotal.Should().Be(17);
        copy.For(Bob).Zones.Battlefield.GetCards().OfType<Land>().Count(land => land.IsTapped)
            .Should().Be(4, "{2} for each attacker");
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task Rule109_5_ATaxFollowsItsControllerInTheCopy()
    {
        var propaganda = (Permanent)_game.Place(Alice, "Propaganda");
        var bears = (Permanent)_game.Place(Bob, "Grizzly Bears");
        using (_game.Game.EnterScope()) propaganda.ChangeController(Carol);
        using var copy = new Copy(_game, Bob);
        var taxes = copy.Sandbox.Game.Services.AttackRestrictions;
        int Cost(Player defender) => taxes.CostToAttack(copy.Of(bears), copy.For(defender));
        (Cost(Alice), Cost(Carol)).Should().Be((0, 2), "Carol controls it");

        copy.Of(propaganda).ChangeController(copy.For(Alice));

        (Cost(Alice), Cost(Carol)).Should().Be((2, 0));
        _game.Services.AttackRestrictions.CostToAttack(bears, Carol).Should().Be(2, "the game copied is unchanged");

        await copy.MoveAsync(propaganda, ZoneType.Graveyard);
        (Cost(Alice), Cost(Carol)).Should().Be((0, 0));
    }

    // ---- flash grants and permissions (CR 601.3, 702.8a) ----

    // Sigarda's Aid grants nothing in a game yet, live or copied (its factory needs a card-build path).
    [Fact(Skip = "Blocked by Majik-Gaming/majik#4790")]
    public async Task Rule702_8a_SigardasAidLetsTheCopyCastAnAuraAtInstantSpeed()
    {
        var aid = _game.Place(Alice, "Sigarda's Aid");
        var aura = _game.Place(Alice, "Bound in Gold", ZoneType.Hand);
        _game.Place(Bob, "Grizzly Bears");
        for (var i = 0; i < 3; i++) _game.Place(Alice, "Plains");
        _game.SetTurn(Bob);
        var live = LiveOffer(Alice);
        live.Should().Contain("cast " + aura.InstanceId);
        using var copy = new Copy(_game, Bob);

        copy.Offer(Alice).Should().Equal(live);
        await copy.MoveAsync(aid, ZoneType.Graveyard);

        copy.Offer(Alice).Should().NotContain("cast " + aura.InstanceId);
        LiveOffer(Alice).Should().Equal(live);
    }

    [Fact]
    public async Task Rule702_8a_TeferisGrantStandsInTheCopyAndEndsThereOnItsControllersTurn()
    {
        var teferi = (Permanent)await _game.EnterAsync(Alice, "Teferi, Time Raveler");
        var divination = _game.Place(Alice, "Divination", ZoneType.Hand);
        for (var i = 0; i < 3; i++) _game.Place(Alice, "Island");
        _game.SetTurn(Alice);
        var plusOne = teferi.Abilities.OfType<Majik.Core.Abilities.LoyaltyAbility>().Single(a => a.LoyaltyChange == 1);
        (await _game.ActAsync(Alice, new PriorityAction.ActivateLoyaltyAbility(plusOne, []))).Should().BeTrue();
        await _game.ResolveAsync();
        _game.SetTurn(Bob, turn: 2);
        var live = LiveOffer(Alice);
        live.Should().Contain("cast " + divination.InstanceId);
        using var copy = new Copy(_game, Bob, turn: 2);

        copy.Offer(Alice).Should().Equal(live);

        // Bob's turn, Carol's, then Alice's: "until your next turn" ends there.
        await copy.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, copy.For(Bob), turnNumber: 2, maxTurns: 4);
        using (copy.Sandbox.Game.EnterScope())
            FlashGrantRegistry.HasGrantedFlash(copy.Of(divination)).Should().BeFalse();
        using (_game.Game.EnterScope())
            FlashGrantRegistry.HasGrantedFlash(divination).Should().BeTrue("the game copied is still on Bob's turn");
    }

    [Fact]
    public async Task Rule601_3_TheTopOfTheLibraryIsPlayableInTheCopyUntilItsSourceLeavesThere()
    {
        var oracle = _game.Place(Alice, "Oracle of Mul Daya");
        _game.SetTurn(Alice);
        var top = Alice.Zones.Library.GetCards().First();
        var live = LiveOffer(Alice);
        live.Should().Contain("land " + top.InstanceId);
        using var copy = new Copy(_game, Alice);

        copy.Offer(Alice).Should().Equal(live);
        await copy.MoveAsync(oracle, ZoneType.Graveyard);

        copy.Offer(Alice).Should().NotContain("land " + top.InstanceId);
        LiveOffer(Alice).Should().Equal(live);
    }

    // ---- player hexproof (CR 702.11) ----

    [Fact]
    public async Task Rule702_11_LeylineOfSanctityStopsATargetedSpellInTheCopyUntilItLeavesThere()
    {
        var leyline = _game.Place(Alice, "Leyline of Sanctity");
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        _game.Place(Bob, "Mountain");
        _game.SetTurn(Bob);
        using var copy = new Copy(_game, Bob);

        // Offered targets are what hexproof changes: Alice is among them only once the Leyline has left.
        async Task<IReadOnlyList<object>> TargetsOfferedToTheBolt()
        {
            copy.Script(Bob).QueueTargets([copy.For(Carol)]);
            (await copy.ActAsync(Bob, new PriorityAction.CastSpell(copy.Of(bolt), []))).Should().BeTrue();
            return copy.Script(Bob).TargetRequestsSeen.Last().LegalCandidates;
        }

        using (var nested = copy.Fork(Bob))
        using (nested.Sandbox.Game.EnterScope())
            PlayerStaticAbilities.HasHexproof(nested.Sandbox.Game.Players[0]).Should().BeTrue("a copy of a copy has it too");

        await copy.MoveAsync(leyline, ZoneType.Graveyard);

        (await TargetsOfferedToTheBolt()).Should().Contain(copy.For(Alice));
        using (_game.Game.EnterScope()) PlayerStaticAbilities.HasHexproof(Alice).Should().BeTrue();
    }

    [Fact]
    public async Task Rule702_11_LeylineOfSanctityKeepsItsControllerOffTheCopysTargets()
    {
        _game.Place(Alice, "Leyline of Sanctity");
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        _game.Place(Bob, "Mountain");
        _game.SetTurn(Bob);
        using var copy = new Copy(_game, Bob);
        copy.Script(Bob).QueueTargets([copy.For(Carol)]);

        (await copy.ActAsync(Bob, new PriorityAction.CastSpell(copy.Of(bolt), []))).Should().BeTrue();

        copy.Script(Bob).TargetRequestsSeen.Last().LegalCandidates
            .Should().Contain(copy.For(Carol)).And.NotContain(copy.For(Alice), "Alice has hexproof");
    }

    [Fact]
    public async Task Rule707_2_ACopyOfLeylineOfSanctityGrantsOnceInTheCopy()
    {
        var leyline = (Permanent)_game.Place(Bob, "Leyline of Sanctity");
        var copier = (Permanent)_game.Place(Alice, "Copy Enchantment", ZoneType.Hand);
        _game.Script(Alice).QueueFromPile(leyline);
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "2U");
        (await _game.CastAsync(Alice, copier)).Should().BeTrue();
        await _game.ResolveAsync();
        using var copy = new Copy(_game, Alice);
        PlayerStaticAbilities.HasHexproof(copy.For(Alice)).Should().BeTrue();

        await copy.MoveAsync(copier, ZoneType.Graveyard);

        PlayerStaticAbilities.HasHexproof(copy.For(Alice)).Should().BeFalse("Alice's copy left, in the copy");
        PlayerStaticAbilities.HasHexproof(copy.For(Bob)).Should().BeTrue();
        using (_game.Game.EnterScope()) PlayerStaticAbilities.HasHexproof(Alice).Should().BeTrue();
    }

    // ---- untap and skip-draw restrictions (CR 502.3, 504.1) ----

    [Fact]
    public async Task Rule502_3_AFrozenCreatureStaysTappedThroughTheCopysUntapStep()
    {
        var bears = (Permanent)_game.Place(Bob, "Grizzly Bears");
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueTargets([bears]);
        await _game.EnterAsync(Alice, "Frost Lynx");
        await _game.ResolveAsync();
        bears.IsTapped.Should().BeTrue();
        using var copy = new Copy(_game, Alice, StepStateType.PostCombatMain);

        await copy.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, copy.For(Alice), turnNumber: 1, maxTurns: 2);

        copy.Of(bears).IsTapped.Should().BeTrue("it doesn't untap during Bob's next untap step");

        // The turn after that it does, in this same copy (the entry came with it).
        await copy.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, copy.For(Bob), turnNumber: 2, maxTurns: 5);
        copy.Of(bears).IsTapped.Should().BeFalse();
        bears.IsTapped.Should().BeTrue("the game copied has not moved");
    }

    [Fact]
    public async Task Rule502_3_AControlChangeMadeInTheCopyMovesTheRestrictionThereOnly()
    {
        var bears = (Permanent)_game.Place(Bob, "Grizzly Bears");
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueTargets([bears]);
        await _game.EnterAsync(Alice, "Frost Lynx");
        await _game.ResolveAsync();
        using (var copy = Copy.Unopened(_game))
        {
            using var nested = copy.UnopenedFork();
            foreach (var node in new[] { nested, copy })
            {
                using (node.Sandbox.Game.EnterScope())
                    node.Sandbox.Game.Services.Effects.Register(
                        Majik.Core.Effects.ControlEffects.Gain(node.Of(bears), node.For(Alice)));

                // Bob's turn and Carol's: no untap step of its controller.
                await node.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, node.For(Alice), turnNumber: 1, maxTurns: 3);
                node.Of(bears).IsTapped.Should().BeTrue();

                // Alice's turn: hers is the next untap step now.
                await node.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, node.For(Carol), turnNumber: 3, maxTurns: 4);
                node.Of(bears).IsTapped.Should().BeTrue("Alice controls it in the copy");

                await node.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, node.For(Alice), turnNumber: 4, maxTurns: 7);
                node.Of(bears).IsTapped.Should().BeFalse();
            }
        }

        bears.Controller.Should().Be(Bob, "the game copied has not moved");
        await _game.RunTurnAsync(Bob, 2);
        bears.IsTapped.Should().BeTrue("it doesn't untap during Bob's next untap step");
        await _game.RunTurnAsync(Bob, 3);
        bears.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule502_3_ACopyTakenAfterTheUntapStepHasNoRestrictionLeft()
    {
        var bears = (Permanent)_game.Place(Bob, "Grizzly Bears");
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueTargets([bears]);
        await _game.EnterAsync(Alice, "Frost Lynx");
        await _game.ResolveAsync();
        Copy? copy = null;
        _game.Script(Bob).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            copy = Copy.Unopened(_game);
            return PriorityAction.Pass;
        });

        await _game.RunTurnAsync(Bob, 2);

        using var made = copy.Should().NotBeNull().And.Subject.As<Copy>();
        made.Open(Bob, StepStateType.Upkeep, turn: 2);
        made.Of(bears).IsTapped.Should().BeTrue("it didn't untap this turn");
        Majik.Core.Effects.UntapStepRestrictions.ShouldSkipUntap(made.Of(bears), made.For(Bob))
            .Should().BeFalse("that untap step has passed");
        await made.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, made.For(Bob), turnNumber: 2, maxTurns: 5);
        made.Of(bears).IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule611_2c_APlayersNextUntapStepRestrictionHoldsAndEndsInTheCopy()
    {
        var island = (Permanent)_game.Place(Bob, "Island");
        var vapors = _game.Place(Alice, "Mana Vapors", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "1U");
        (await _game.CastAsync(Alice, vapors, Bob)).Should().BeTrue();
        await _game.ResolveAsync();
        using (_game.Game.EnterScope()) island.Tap();
        using (var copy = Copy.Unopened(_game))
        {
            using var nested = copy.UnopenedFork();
            foreach (var node in new[] { nested, copy })
            {
                // A land Bob gets in the copy only, after the spell resolved there and here.
                Permanent late;
                using (node.Sandbox.Game.EnterScope())
                {
                    late = (Permanent)node.Sandbox.Game.CreateCard(node.For(Bob), "Forest");
                    node.Sandbox.Game.Place(node.For(Bob), late, ZoneType.Battlefield);
                    late.Tap();
                }

                await node.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, node.For(Alice), turnNumber: 1, maxTurns: 2);
                node.Of(island).IsTapped.Should().BeTrue("it doesn't untap during Bob's next untap step");
                late.IsTapped.Should().BeTrue("nor does a land he got afterwards");

                await node.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, node.For(Bob), turnNumber: 2, maxTurns: 5);
                node.Of(island).IsTapped.Should().BeFalse();
                late.IsTapped.Should().BeFalse();
            }
        }

        island.IsTapped.Should().BeTrue("the game copied has not moved");
        await _game.RunTurnAsync(Bob, 2);
        island.IsTapped.Should().BeTrue("and still has its restriction");
        await _game.RunTurnAsync(Bob, 3);
        island.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule502_3_BendersWaterskinUntapsInTheCopyDuringAnotherPlayersUntapStep()
    {
        var waterskin = (Permanent)_game.Place(Alice, "Bender's Waterskin");
        _game.SetTurn(Alice);
        using (_game.Game.EnterScope()) waterskin.Tap();
        using var copy = new Copy(_game, Alice, StepStateType.PostCombatMain);
        copy.Of(waterskin).IsTapped.Should().BeTrue();

        await copy.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, copy.For(Alice), turnNumber: 1, maxTurns: 2);

        copy.Of(waterskin).IsTapped.Should().BeFalse("it untaps during Bob's untap step");
        waterskin.IsTapped.Should().BeTrue("the game copied has not moved");
    }

    [Fact]
    public async Task Rule504_1_TheCopysDrawStepIsSkippedUnderNecropotence()
    {
        _game.Place(Bob, "Necropotence");
        _game.SetTurn(Alice);
        using var copy = new Copy(_game, Alice, StepStateType.PostCombatMain);
        var bobs = copy.For(Bob).Zones.Hand.GetCards().Count();

        await copy.Sandbox.ResumeAsync(PhaseStateType.PostCombatMain, copy.For(Alice), turnNumber: 1, maxTurns: 2);

        copy.For(Bob).Zones.Hand.GetCards().Count().Should().Be(bobs, "Bob's draw step was skipped");
        copy.For(Bob).Zones.Library.GetCards().Count().Should().Be(10);
    }

    // ---- owed combat phases (CR 500.8) ----

    [Fact]
    public async Task Rule500_8_TheCombatPhaseStillOwedIsTakenInTheCopy()
    {
        var aurelia = (Permanent)_game.Place(Alice, "Aurelia, the Warleader");
        _game.SetTurn(Alice, turn: 2);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(aurelia, Bob)]));
        _game.Script(Alice).QueueAttackers(CombatPlan.None);
        Copy? copy = null;
        _game.Script(Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            // As the bot does: the copy is made inside the live run, on a priority decision.
            copy = Copy.Unopened(_game);
            return PriorityAction.Pass;
        });
        await _game.RunTurnAsync(Alice, turn: 2);
        using var made = copy.Should().NotBeNull().And.Subject.As<Copy>();
        made.Open(Alice, StepStateType.CombatDamage, turn: 2);
        var before = made.For(Bob).LifeTotal;
        var attack = new CombatPlan([new AttackerDeclaration(made.Of(aurelia), made.For(Bob))]);
        made.Script(Alice).QueueAttackers(attack);
        made.Script(Alice).QueueAttackers(attack);

        await made.Sandbox.ResumeAsync(PhaseStateType.Combat, made.For(Alice), turnNumber: 2, maxTurns: 2);

        made.For(Bob).LifeTotal.Should().Be(before - 6, "the combat being played and the one owed");
    }

    // ---- what is offered ----

    private List<string> LiveOffer(Player player)
    {
        using var scope = _game.Game.EnterScope();
        return Lines(PriorityLegalActions.Build(_game.Context(player), _game.Services.Effects));
    }

    private static List<string> Lines(Majik.Core.Api.Dtos.LegalActionsDto actions) =>
    [
        .. actions.PlayableLandIds.Select(id => "land " + id)
            .Concat(actions.CastableCardIds.Select(id => "cast " + id))
            .Concat(actions.ActivatableAbilities.Select(a => $"{a.Kind} {a.PermanentInstanceId}"))
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>A copy of the game as the bot's search makes one, with a scripted agent per seat.</summary>
    private sealed class Copy : IDisposable
    {
        private readonly Dictionary<Player, ScriptedAgent> _scripts = new();
        private IDisposable? _scope;

        private Copy(IReadOnlyList<Player> players, Majik.Core.Game.GameServices services, Majik.Core.Game.TurnState? turns)
        {
            Sandbox = SandboxGame.From(players, new GameRandom(7),
                player => _scripts[player] = new ScriptedAgent { PlainAnswers = true },
                services.Stack, turns, services.Cards);
        }

        public Copy(TestGame live, Player active, StepStateType step = StepStateType.PreCombatMain, int turn = 1)
            : this(live.Players, live.Services, live.Context().TurnState) => Open(active, step, turn);

        public static Copy Unopened(TestGame live) => new(live.Players, live.Services, live.Context().TurnState);

        public SandboxGame Sandbox { get; }

        /// <summary>Put the copy's stores on this flow (call it in the flow that reads them).</summary>
        public void Open(Player active, StepStateType step, int turn)
        {
            _scope = Sandbox.Driver.Open();
            Sandbox.Driver.SetPosition(For(active), turn, step);
        }

        /// <summary>A copy of this copy, to be played on from where it is.</summary>
        public Copy UnopenedFork() =>
            new(Sandbox.Game.Players, Sandbox.Game.Services, Sandbox.Game.Services.TurnState);

        /// <summary>A copy of this copy, a nested node of the search.</summary>
        public Copy Fork(Player active)
        {
            var nested = new Copy(Sandbox.Game.Players, Sandbox.Game.Services, Sandbox.Game.Services.TurnState);
            nested.Open(Sandbox.Game.Players.Single(p => p.Id == active.Id), StepStateType.PreCombatMain, 1);
            return nested;
        }

        public Player For(Player live) => Sandbox.State.Players.Single(p => p.Id == live.Id);

        public T Of<T>(T live) where T : ICard => (T)Sandbox.State.CardMap[live.InstanceId];

        public ScriptedAgent Script(Player live) => _scripts[For(live)];

        public List<string> Offer(Player live)
        {
            var player = Sandbox.Game.Players.Single(p => p.Id == live.Id);
            return Lines(PriorityLegalActions.Build(Sandbox.Driver.ContextFor(player), Sandbox.Game.Services.Effects));
        }

        public async Task MoveAsync(ICard live, ZoneType to)
        {
            using var scope = Sandbox.Game.EnterScope();
            var card = Of((Card)live);
            var player = card.Controller ?? card.Owner!;
            await Sandbox.Game.Services.Zones.MoveCardAsync(card, card.Zone, to,
                new Majik.Core.Abilities.ResolutionContext(player, null, Sandbox.Driver.ContextFor(player),
                    Array.Empty<IReadOnlyList<object>>()),
                player);
        }

        public async Task<bool> ActAsync(Player live, PriorityAction action)
        {
            using var scope = Sandbox.Game.EnterScope();
            return await Sandbox.Driver.ActAsync(For(live), action);
        }

        public void Dispose() => _scope?.Dispose();
    }
}
