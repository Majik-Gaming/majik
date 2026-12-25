using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.LayerMatrix;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6450 — the crew cost and its result where the plain game says nothing
/// (CR 702.122a–d, 602.2b, 734.1): an illegal choice taps nothing and keeps the
/// prompt, a creature's power is read through the layers, a Vehicle that is
/// tapped can still be crewed; who the Vehicle's controller is when the ability
/// resolves (CR 109.5), a removed ability (CR 113.7a), a Vehicle that left and
/// came back (CR 400.7), a countered and a copied crew ability (CR 701.6, 707.10),
/// a player who leaves (CR 800.4a), a saved game and the bot.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CrewAdversarialInAGameTests
{
    private const string Crusher = "Irontread Crusher";
    private const string Schooner = "Sleek Schooner";
    private const int Seed = 6450;

    private static ActivatedAbility Crew(ICard vehicle) =>
        vehicle.Abilities.OfType<ActivatedAbility>().Single(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true);

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static Permanent On(LiveTable t, Player player, string name) => (Permanent)t.In(player, ZoneType.Battlefield, name);

    [Fact]
    public async Task Rule602_2b_AnIllegalChoiceOfCrewTapsNothingAndKeepsThePrompt()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Bound in Gold"], Battlefield: [Crusher, "Hill Giant", "Grizzly Bears", "Memnite", "Ornithopter", "Will-o'-the-Wisp", "Plains", "Plains", "Plains"]),
            new Seat(Battlefield: ["Hill Giant"]));
        var crusher = On(t, t.Alice, Crusher);
        var giant = On(t, t.Alice, "Hill Giant");
        var bears = On(t, t.Alice, "Grizzly Bears");
        var memnite = On(t, t.Alice, "Memnite");
        var ornithopter = On(t, t.Alice, "Ornithopter");
        var wisp = On(t, t.Alice, "Will-o'-the-Wisp");
        var bobsGiant = On(t, t.Bob, "Hill Giant");
        t.PreferTargets.Add(memnite.InstanceId);
        var refusals = new Dictionary<string, string?>();
        t.ChoiceAnswer = p =>
        {
            if (p.Candidates is null || p.Candidates.All(c => c.InstanceId != giant.InstanceId)) return null;
            void Refused(string what, params Permanent[] picks)
            {
                try
                {
                    t.Facade.SubmitAsync(new ChoiceCommand(p.ChoiceView!.Kind, picks.Select(x => x.InstanceId).ToList())
                        { PlayerId = p.PlayerId }).GetAwaiter().GetResult();
                    refusals[what] = null;
                }
                catch (InvalidOperationException ex) { refusals[what] = ex.Message; }
            }
            p.Candidates.Select(c => c.InstanceId).Should().BeEquivalentTo(
                [giant.InstanceId, bears.InstanceId, wisp.InstanceId], "a tapped, a bound, a stolen and the Vehicle itself are not offered");
            Refused("too little power", bears);
            Refused("three plus negative one", giant, wisp);
            Refused("the Vehicle itself", crusher);
            Refused("twice the same", bears, bears);
            Refused("a tapped creature", ornithopter, giant);
            Refused("a creature that can't crew", memnite, giant);
            Refused("another player's creature", bobsGiant, bears);
            return new ChoiceCommand(p.ChoiceView!.Kind, [giant.InstanceId, bears.InstanceId, wisp.InstanceId]);
        };
        bool? crewed = null;

        await t.RunAsync(Look.InMain(t,
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Bound in Gold")),
            () =>
            {
                ornithopter.Tap();
                t.Facade.Game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(wisp, -1, 0));
                wisp.GetEffectivePower().Should().Be(-1);
                return new ActivateAbilityCommand(crusher.InstanceId, Crew(crusher).Id);
            },
            () => { crewed = crusher.IsEffectivelyCreature(); return null; }));

        t.Problems.Should().BeEmpty();
        refusals.Should().HaveCount(7).And.NotContainValue(null);
        giant.IsTapped.Should().BeTrue();
        bears.IsTapped.Should().BeTrue();
        wisp.IsTapped.Should().BeTrue();
        memnite.IsTapped.Should().BeFalse();
        bobsGiant.IsTapped.Should().BeFalse();
        crewed.Should().BeTrue("3 + 2 - 1 is enough for crew 3 (CR 702.122a)");
    }

    [Fact]
    public async Task Rule613_4c_PowerIsReadThroughTheLayers_AndMoreThanEnoughIsAllowed()
    {
        using var game = new TestGame();
        var crusher = Put(game, game.Alice, Crusher);
        var memnite = Put(game, game.Alice, "Memnite");
        var other = Put(game, game.Alice, "Memnite");
        (await game.ActivateAsync(game.Alice, Crew(crusher))).Should().BeFalse("two 1/1s are 2 power");
        Put(game, game.Alice, "Anthem of Champions");

        (await game.ActivateAsync(game.Alice, Crew(crusher))).Should().BeTrue("the anthem makes the two 1/1s 4 power");
        memnite.IsTapped.Should().BeTrue();
        other.IsTapped.Should().BeTrue();
        await game.ResolveAsync();

        crusher.IsEffectivelyCreature().Should().BeTrue();
        (crusher.GetEffectivePower(), crusher.GetEffectiveToughness()).Should().Be((7, 7), "the anthem pumps it as a creature too");
    }

    [Fact]
    public async Task Rule702_122a_AnAnimatedVehicleCanBeCrewedAgainButCannotCrewItself()
    {
        using var game = new TestGame();
        var schooner = Put(game, game.Alice, Schooner);
        Put(game, game.Alice, "Memnite");
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers, turn: 2);
        var crew = Crew(schooner);
        (await game.ActivateAsync(game.Alice, crew)).Should().BeTrue("crew has no sorcery timing restriction");
        await game.ResolveAsync();

        (await game.ActivateAsync(game.Alice, crew)).Should().BeFalse("the only untapped creature is the Vehicle itself");
        var equipment = Put(game, game.Alice, "Bonesplitter");
        equipment.AttachTo(schooner);
        schooner.Counters.Add(Counters.CounterType.PlusOnePlusOne, 1);
        var fresh = (Permanent)game.Place(game.Alice, "Memnite");
        (await game.ActivateAsync(game.Alice, crew)).Should().BeTrue();
        await game.ResolveAsync();

        fresh.IsTapped.Should().BeTrue();
        schooner.IsTapped.Should().BeFalse();
        equipment.AttachedTo.Should().BeSameAs(schooner);
        (schooner.GetEffectivePower(), schooner.GetEffectiveToughness()).Should().Be((7, 4));
        Crew(schooner).Should().BeSameAs(crew);
    }

    [Fact]
    public async Task Rule702_122a_ATappedVehicleCanStillBeCrewed()
    {
        using var game = new TestGame();
        var schooner = Put(game, game.Alice, Schooner);
        Put(game, game.Alice, "Memnite");
        schooner.Tap();

        (await game.ActivateAsync(game.Alice, Crew(schooner))).Should().BeTrue("crew is not the tap symbol (CR 602.2b)");
        await game.ResolveAsync();

        schooner.IsEffectivelyCreature().Should().BeTrue();
        schooner.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task Rule301_7a_CrewSetsNoPowerOrToughness_AndKeepsTheOtherTypes()
    {
        using var game = new TestGame();
        var schooner = Put(game, game.Alice, Schooner);
        Put(game, game.Alice, "Memnite");
        using (game.Game.EnterScope())
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(schooner, 1, 1));

        (await game.ActivateAsync(game.Alice, Crew(schooner))).Should().BeTrue();
        schooner.IsEffectivelyCreature().Should().BeFalse("nothing happens until the ability resolves");
        await game.ResolveAsync();

        schooner.IsEffectivelyCreature().Should().BeTrue();
        schooner.HasType(CardType.Artifact).Should().BeTrue();
        schooner.HasSubtype(CardSubtype.Vehicle).Should().BeTrue();
        (schooner.GetEffectivePower(), schooner.GetEffectiveToughness()).Should()
            .Be((1, 1), "an effect that sets base power and toughness keeps applying (CR 613.4b)");
    }

    [Fact]
    public async Task Rule109_5_AVehicleStolenAfterTheCostIsPaidAnimatesUnderItsNewController()
    {
        using var game = new TestGame(carol: new());
        var schooner = Put(game, game.Alice, Schooner);
        var memnite = Put(game, game.Alice, "Memnite");
        (await game.ActivateAsync(game.Alice, Crew(schooner))).Should().BeTrue();
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(schooner, game.Bob));

        await game.ResolveAsync();

        schooner.Controller.Should().Be(game.Bob);
        schooner.IsEffectivelyCreature().Should().BeTrue("the object is the same (CR 400.7)");
        memnite.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task Rule113_7a_LosingItsAbilitiesAfterActivationStillResolves()
    {
        using var game = new TestGame();
        var schooner = Put(game, game.Alice, Schooner);
        Put(game, game.Alice, "Memnite");
        (await game.ActivateAsync(game.Alice, Crew(schooner))).Should().BeTrue();
        using (game.Game.EnterScope())
            game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(schooner));

        await game.ResolveAsync();

        schooner.IsEffectivelyCreature().Should().BeTrue();
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    public async Task Rule400_7_AVehicleThatLeftAndCameBackIsNotAnimated(ZoneType to)
    {
        using var game = new TestGame();
        var schooner = Put(game, game.Alice, Schooner);
        var memnite = Put(game, game.Alice, "Memnite");
        (await game.ActivateAsync(game.Alice, Crew(schooner))).Should().BeTrue();
        game.Leave(schooner, to);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(schooner, to, ZoneType.Battlefield, game.Alice);

        await game.ResolveAsync();

        schooner.Zone.Should().Be(ZoneType.Battlefield);
        schooner.IsEffectivelyCreature().Should().BeFalse("it is a new object (CR 400.7)");
        memnite.IsTapped.Should().BeTrue("the cost stays paid");
    }

    [Fact]
    public async Task Rule701_6a_ACounteredCrewAbilityKeepsItsCostPaid()
    {
        using var game = new TestGame();
        var schooner = Put(game, game.Alice, Schooner);
        var memnite = Put(game, game.Alice, "Memnite");
        var talesEnd = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        game.AddMana(game.Bob, "{1}{U}");
        (await game.ActivateAsync(game.Alice, Crew(schooner))).Should().BeTrue();
        (await game.CastAsync(game.Bob, talesEnd, game.Services.Stack.GetAll().Single())).Should().BeTrue();

        await game.ResolveAsync();

        schooner.IsEffectivelyCreature().Should().BeFalse("the ability was countered");
        memnite.IsTapped.Should().BeTrue("costs are not refunded (CR 601.2h, 602.2b)");
    }

    [Fact]
    public async Task Rule707_10_ACopiedCrewAbilityPaysNoSecondCrew_AndBothEndAtCleanup()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library));
        var schooner = Put(game, game.Alice, Schooner);
        var first = Put(game, game.Alice, "Memnite");
        var spare = Put(game, game.Alice, "Memnite");
        var tapped = game.Record<PermanentTappedEvent>();
        (await game.ActivateAsync(game.Alice, Crew(schooner))).Should().BeTrue();
        using (game.Game.EnterScope())
            OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)game.Services.Stack.Top!,
                game.Alice, game.Services.EventBus);
        game.Services.Stack.GetAll().Should().HaveCount(2);

        await game.ResolveAsync();

        schooner.IsEffectivelyCreature().Should().BeTrue();
        tapped.Should().ContainSingle("the copy pays nothing (CR 707.10)");
        (first.IsTapped ^ spare.IsTapped).Should().BeTrue();
        await game.RunTurnAsync(game.Bob);
        schooner.IsEffectivelyCreature().Should().BeFalse("both effects end in cleanup (CR 514.2)");
    }

    [Fact]
    public async Task Rule702_122_CrewingTwiceIsLegal_AndEachTimeIsPaid()
    {
        var t = LiveTable.Create(new Seat(Battlefield: [Schooner, "Memnite", "Memnite"]), new Seat());
        var schooner = On(t, t.Alice, Schooner);
        var mates = t.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Memnite").Cast<Permanent>().ToList();
        var next = 0;
        t.ChoiceAnswer = p => new ChoiceCommand(p.ChoiceView!.Kind, [mates[next++].InstanceId]);
        var sent = 0;
        bool? creatureNextTurn = null;

        await t.RunAsync(p =>
        {
            if (!Look.Ready(t, p)) return null;
            if (!t.AliceTurn) { creatureNextTurn ??= schooner.IsEffectivelyCreature(); return null; }
            // The second activation goes on the stack above the first (CR 602.2).
            if (!t.IsMain || sent == 2) return null;
            sent++;
            return new ActivateAbilityCommand(schooner.InstanceId, Crew(schooner).Id);
        }, maxTurns: 2);

        t.Problems.Should().BeEmpty();
        sent.Should().Be(2);
        mates.Should().OnlyContain(m => m.IsTapped);
        creatureNextTurn.Should().BeFalse();
    }

    [Fact]
    public async Task Rule800_4a_TheVehiclesOwnerConcedingTakesItAwayWithItsCrewAbilityOnTheStack()
    {
        using var game = new TestGame(carol: new());
        var schooner = Put(game, game.Alice, Schooner);
        var bobs = Put(game, game.Bob, "Memnite");
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(schooner, game.Bob));
        game.SetTurn(game.Bob);
        (await game.ActivateAsync(game.Bob, Crew(schooner))).Should().BeTrue("Bob controls it and pays with his creature");
        var leaving = game.Game.ConcedeWhenNextChecked(game.Alice);

        await game.ResolveAsync();
        await leaving;

        game.Bob.Zones.Battlefield.GetCards().Should().NotContain(schooner);
        schooner.IsEffectivelyCreature().Should().BeFalse("its owner left the game with it");
        bobs.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Rule603_2c_EveryTapTriggerSeesTheWholePaidCrew_BeforeTheAbilityResolves(int order)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library[..8]));
        var crusher = Put(game, game.Alice, Crusher);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var memnite = Put(game, game.Alice, "Memnite");
        // CR 616.1. The first trigger's draw has two dredge replacements. After dredging
        // five, only three cards remain so the other trigger draws normally.
        var imps = Enumerable.Range(0, 2).Select(_ => game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard)).ToArray();
        game.Script(game.Alice).QueueReplacementOrder(order);
        game.Script(game.Alice).QueueYesNo(true);
        var seen = new List<(bool Bears, bool Memnite, bool Crewed)>();
        // Two "whenever this becomes tapped" abilities, one on each crewmate.
        foreach (var mate in new[] { bears, memnite })
        {
            var trigger = new TriggeredAbility(mate, game.Alice, Triggers.OnThisBecomesTapped(mate), effects:
            [
                new Effect("draw a card and note the crew", async ctx =>
                {
                    await Fx.DrawCardsAsync(game.Alice, 1, ctx);
                    seen.Add((bears.IsTapped, memnite.IsTapped, crusher.IsEffectivelyCreature()));
                }),
            ]);
            mate.AddAbility(trigger);
            game.Services.Triggers.RegisterTriggeredAbility(trigger);
        }

        (await game.ActivateAsync(game.Alice, Crew(crusher))).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).ReplacementOrdersAsked.Should().ContainSingle();
        game.Alice.Zones.Hand.CardsView.Should().HaveCount(2);
        game.Alice.Zones.Hand.CardsView.First().Should().BeSameAs(imps[order]);
        seen.Should().HaveCount(2, "each tap triggers (CR 603.2c)")
            .And.OnlyContain(s => s.Bears && s.Memnite, "they were tapped together, as one cost (CR 601.2h)")
            .And.OnlyContain(s => !s.Crewed, "the triggers resolve above the crew ability (CR 603.3)");
        crusher.IsEffectivelyCreature().Should().BeTrue();
    }

    [Fact]
    public async Task Rule734_1_ASavedGameAtTheCrewChoiceReplaysTheSameAnswer()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        LiveTable Position() => LiveTable.Create(new Seat(Battlefield: [Crusher, "Hill Giant", "Grizzly Bears"]), new Seat());
        var table = Position();
        using var original = table.Facade;
        var crusher = On(table, table.Alice, Crusher);
        var giant = On(table, table.Alice, "Hill Giant");
        GameSnapshot? atChoice = null;
        table.ChoiceAnswer = p =>
        {
            atChoice = original.SaveSnapshot();
            return new ChoiceCommand(p.ChoiceView!.Kind, [giant.InstanceId]);
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(crusher.InstanceId, Crew(crusher).Id)));

        table.Problems.Should().BeEmpty();
        atChoice.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(atChoice))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        IDisposable? subscription = null;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            onFacadeCreated: f => subscription = f.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        using var replaySubscription = subscription;
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompt.ChoiceView is null)
            prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        await replay.SubmitAsync(new ChoiceCommand(prompt.ChoiceView.Kind, [giant.InstanceId]) { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound);

        var replayedGiant = replay.Alice.Zones.Battlefield.GetCards().Cast<Permanent>().Single(c => c.Name == "Hill Giant");
        var replayedBears = replay.Alice.Zones.Battlefield.GetCards().Cast<Permanent>().Single(c => c.Name == "Grizzly Bears");
        replayedGiant.IsTapped.Should().BeTrue("the recorded choice is the same creature");
        replayedBears.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task ABot_PaysASufficientCrewAndSeesNoUseInAPendingSecondOne()
    {
        using var game = new TestGame();
        var crusher = Put(game, game.Alice, Crusher);
        var giant = Put(game, game.Alice, "Hill Giant");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var memnite = Put(game, game.Alice, "Memnite");
        game.SetAgent(game.Alice, new HeuristicBotAgent());
        game.SetTurn(game.Alice, StepStateType.BeginningOfCombat);
        var crew = Crew(crusher);
        crew.WouldChangeAnythingNow(game.Context()).Should().BeTrue("crewing gets an attacker before combat");

        (await game.ActivateAsync(game.Alice, crew)).Should().BeTrue();

        (memnite.IsTapped, bears.IsTapped, giant.IsTapped).Should()
            .Be((true, true, false), "Memnite and Grizzly Bears are the cheapest 3 power: it taps what it needs and no more");
        crew.WouldChangeAnythingNow(game.Context()).Should().BeFalse("the ability is waiting on the stack");
        await game.ResolveAsync();
        crew.WouldChangeAnythingNow(game.Context()).Should().BeFalse("it is a creature already");
    }

    [Theory]
    [InlineData(StepStateType.BeginningOfCombat)]
    [InlineData(StepStateType.DeclareAttackers)]
    public void ABot_CrewsToBlockInAnotherPlayersCombat(StepStateType step)
    {
        using var game = new TestGame();
        var schooner = Put(game, game.Alice, Schooner);
        Put(game, game.Alice, "Memnite");
        game.SetTurn(game.Bob, step, turn: 2);

        Crew(schooner).WouldChangeAnythingNow(game.Context(game.Alice)).Should().BeTrue();
    }
}
