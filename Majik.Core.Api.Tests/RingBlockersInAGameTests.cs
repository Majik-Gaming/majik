using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Layers;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed partial class RingBlockersInAGameTests
{
    private const StepStateType Blocks = StepStateType.DeclareBlockers;
    private const StepStateType Damage = StepStateType.CombatDamage;

    private static TestGame NewGame()
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains"]);
        return new TestGame(seat, seat, seat);
    }

    private static Creature Body(TestGame game, Player player, string name, int power, int toughness) =>
        game.Place(player, new Creature(name, "{1}", power, toughness));

    private static void Tempt(TestGame game, Permanent bearer, int times = 1)
    {
        for (var i = 0; i < times; i++)
            game.Alice.TheRingTemptsYou(bearer, game.Services.EventBus, game.Services.Triggers, () => game.Players);
    }

    private static void Fight(TestGame game, Player attacker, Permanent bearer, params Permanent[] blockers)
    {
        game.Script(attacker).QueueAttackers(new CombatPlan([new AttackerDeclaration(bearer, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan(
            blockers.Select(blocker => new BlockerDeclaration(blocker, bearer)).ToArray()));
    }

    private static void AtPriority(TestGame game, Player player, StepStateType step, Action action) =>
        game.Script(player).QueuePriorityAt(step, _ =>
        {
            action();
            return PriorityAction.Pass;
        });

    private static TriggeredAbility[] RingFirings(TestGame game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(t => t.Source == game.Alice).ToArray();

    private static void Blink(TestGame game, Permanent creature)
    {
        var owner = creature.Owner!;
        game.Services.Zones.MoveCard(creature, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(creature, ZoneType.Exile, ZoneType.Battlefield, owner);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ASeparateFiringNamesEachBlockerAtThreeTempts(int count)
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 4, 9);
        var first = Body(game, game.Bob, "First blocker", 1, 6);
        var second = Body(game, game.Bob, "Second blocker", 2, 7);
        Tempt(game, bearer, count);
        Fight(game, game.Alice, bearer, first, second);
        var firings = Array.Empty<TriggeredAbility>();
        var delayed = new List<TriggeredAbility>();
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        AtPriority(game, game.Alice, Blocks, () => firings = RingFirings(game));
        AtPriority(game, game.Alice, StepStateType.EndOfCombat, () => delayed.AddRange(RingFirings(game)));

        await game.RunTurnAsync(game.Alice);

        firings.Select(t => t.Id).Should().OnlyHaveUniqueItems();
        firings.Select(t => t.TriggeringObject?.Card).Should().BeEquivalentTo(
            count == 3 ? new Permanent[] { first, second } : []);
        delayed.Should().HaveCount(count == 3 ? 2 : 0, "CR 511.2 puts delayed abilities on the stack");
        sacrifices.Select(e => e.SacrificedCard).Should().BeEquivalentTo(
            count == 3 ? new Permanent[] { first, second } : []);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    public Task TalesEndCountersOnlyItsOwnFiring(bool counterSecond, bool redesignate, bool blink) =>
        CounterOneFiring("Tale's End", counterSecond, redesignate, blink);

    [Theory(Skip = "Blocked by Majik-Gaming/majik#4168")]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    public Task ConsignCountersOnlyItsOwnFiring(bool counterSecond, bool redesignate, bool blink) =>
        CounterOneFiring("Consign to Memory", counterSecond, redesignate, blink);

    private static async Task CounterOneFiring(string name, bool counterSecond, bool redesignate, bool blink)
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 4, 9);
        var secondBearer = Body(game, game.Alice, "New bearer", 1, 1);
        var first = Body(game, game.Bob, "First blocker", 1, 6);
        var second = Body(game, game.Bob, "Second blocker", 2, 7);
        var countered = counterSecond ? second : first;
        var remaining = counterSecond ? first : second;
        var counterspell = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Plains");
        Tempt(game, bearer, 3);
        Fight(game, game.Alice, bearer, first, second);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        if (redesignate)
            game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
            {
                if (e.StackObject is Majik.Core.Spells.ISpell spell && spell.Card == counterspell)
                    Tempt(game, secondBearer);
            });
        var script = game.Script(game.Alice);
        script.QueueFromHand(cards => cards.First(card => card != counterspell));
        TriggeredAbility? attempted = null;
        script.QueuePriorityAt(Blocks, _ =>
        {
            var firing = RingFirings(game).SingleOrDefault(t => t.TriggeringObject?.Card == countered);
            if (firing == null) return PriorityAction.Pass;
            attempted = firing;
            script.QueueTargets([firing]);
            return new PriorityAction.CastSpell(counterspell, [firing]);
        });
        if (blink) AtPriority(game, game.Alice, Damage, () => Blink(game, remaining));

        await game.RunTurnAsync(game.Alice);

        attempted.Should().NotBeNull("each blocker has a separately targetable ability (CR 113.7a)");
        counterspell.Zone.Should().Be(ZoneType.Graveyard);
        script.ActionsReversed.Should().BeEmpty();
        resolved.Select(e => e.StackObject).OfType<Majik.Core.Spells.ISpell>().Select(spell => spell.Card)
            .Should().ContainSingle(card => card == counterspell);
        resolved.Should().NotContain(e => e.StackObject == attempted);
        if (redesignate) game.Alice.Ring!.RingBearer.Should().BeSameAs(secondBearer);
        sacrifices.Select(e => e.SacrificedCard).Should().BeEquivalentTo(blink ? [] : new[] { remaining });
    }

    [Theory]
    [InlineData("redesignate", true, true)]
    [InlineData("blink blocker", false, true)]
    [InlineData("remove blocker", true, true)]
    [InlineData("kill bearer", true, true)]
    [InlineData("third tempt", false, false)]
    public async Task AResponseDoesNotChangeWhichObjectsTheRingNamed(string response, bool firstGone, bool secondGone)
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 4, 9);
        var first = Body(game, game.Bob, "First blocker", 1, 6);
        var second = Body(game, game.Bob, "Second blocker", 2, 7);
        var other = Body(game, game.Alice, "New bearer", 1, 1);
        Tempt(game, bearer, response == "third tempt" ? 2 : 3);
        Fight(game, game.Alice, bearer, first, second);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        AtPriority(game, game.Alice, Blocks, () =>
        {
            switch (response)
            {
                case "redesignate": Tempt(game, other); break;
                case "blink blocker": Blink(game, first); break;
                case "remove blocker": first.RemoveFromCombat(); break;
                case "kill bearer": game.Leave(bearer, ZoneType.Graveyard); break;
                case "third tempt": Tempt(game, bearer); break;
            }
        });

        await game.RunTurnAsync(game.Alice);

        sacrifices.Any(e => e.SacrificedCard == first).Should().Be(firstGone);
        sacrifices.Any(e => e.SacrificedCard == second).Should().Be(secondGone);
        if (response == "blink blocker") first.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFaceDownBlockerTurnedFaceUpInResponseIsStillTheObjectNamed(bool blinkedToo)
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 4, 9);
        var card = game.Place(game.Bob, "Hill Giant", ZoneType.Library);
        game.Bob.Zones.Library.RemoveCard(card);
        var faceDown = ManifestEffect.ManifestCard(game.Bob, card, game.Services.Zones);
        Tempt(game, bearer, 3);
        Fight(game, game.Alice, bearer, faceDown);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var named = false;
        AtPriority(game, game.Alice, Blocks, () =>
        {
            named = RingFirings(game).Single().TriggeringObject?.Object == faceDown.Ref;
            bearer.Counters.Add(CounterType.MinusOneMinusOne, 4); // deals no combat damage to the blocker
            var faceUp = faceDown.TryTurnFaceUp()!;
            if (blinkedToo) Blink(game, faceUp);
        });

        await game.RunTurnAsync(game.Alice);

        named.Should().BeTrue();
        sacrifices.Select(e => e.SacrificedCard).Should().BeEquivalentTo(blinkedToo ? [] : new[] { card },
            "CR 708.8 keeps the object named, and CR 400.7 ends it");
    }

    [Fact]
    public async Task GorgonRecluseDoesNotDestroyTheNewObjectOfABlinkedBlocker()
    {
        using var game = NewGame();
        var gorgon = (Permanent)game.Place(game.Alice, "Gorgon Recluse");
        var blocker = Body(game, game.Bob, "Blocker", 1, 6);
        var oldObject = blocker.Ref;
        Fight(game, game.Alice, gorgon, blocker);
        var fired = false;
        AtPriority(game, game.Alice, Blocks, () =>
        {
            fired = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Any(t => t.Source == gorgon && t.TriggeringObject?.Card == blocker);
            Blink(game, blocker);
        });

        await game.RunTurnAsync(game.Alice);

        fired.Should().BeTrue();
        blocker.Ref.Should().NotBe(oldObject);
        blocker.Zone.Should().Be(ZoneType.Battlefield, "CR 400.7 and 603.7c");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACreaturePutBlockingGetsItsOwnFiring(bool brimaz)
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 3, 10);
        Tempt(game, bearer, 3);
        var blocker = brimaz ? (Permanent)game.Place(game.Bob, "Brimaz, King of Oreskos")
            : new Creature("New blocker", "{1}", 1, 6);
        Fight(game, game.Alice, bearer, brimaz ? [blocker] : []);
        var names = new List<string>();
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { TriggeringObject.Card: { } card } firing
                && firing.Source == game.Alice)
                names.Add(card.Name);
        });
        AtPriority(game, game.Alice, Blocks, () =>
        {
            if (brimaz) return;
            game.Enter(game.Bob, blocker);
            EntersAttacking.Block(blocker, bearer);
            EntersAttacking.Block(blocker, bearer); // CR 509.3d: an existing pair does not trigger again.
        });

        await game.RunTurnAsync(game.Alice);

        var expected = brimaz ? new[] { blocker.Name, "Cat Soldier Token" } : [blocker.Name];
        names.Should().Equal(expected);
        sacrifices.Select(e => e.SacrificedCard.Name).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task OnlyThePairWithTheBearerFiresWhenOneCreatureBlocksTwoAttackers()
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 4, 9);
        var other = Body(game, game.Alice, "Other attacker", 1, 3);
        var blocker = Body(game, game.Bob, "Blocker", 1, 9);
        game.Place(game.Bob, "High Ground");
        Tempt(game, bearer, 3);
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(bearer, game.Bob), new AttackerDeclaration(other, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan(
            [new BlockerDeclaration(blocker, bearer), new BlockerDeclaration(blocker, other)]));
        var pairCount = 0;
        var count = 0;
        AtPriority(game, game.Alice, Blocks, () =>
        {
            count = RingFirings(game).Length;
            pairCount = game.Game.Combat!.AttackersBlockedBy(blocker).Count;
        });

        await game.RunTurnAsync(game.Alice);

        pairCount.Should().Be(2);
        count.Should().Be(1);
    }

    [Theory]
    [InlineData("steal")]
    [InlineData("steal and return")]
    [InlineData("blink")]
    public async Task ADesignationEndsOnControlChangeOrANewObject(string change)
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 2, 9);
        var blocker = Body(game, game.Bob, "Blocker", change == "steal" ? 1 : 4, 9);
        Tempt(game, bearer, 3);
        switch (change)
        {
            case "steal": bearer.SetController(game.Carol); break;
            case "steal and return": bearer.SetController(game.Carol); bearer.SetController(game.Alice); break;
            case "blink": Blink(game, bearer); break;
        }
        bearer.ClearSummoningSickness();
        var attacker = bearer.Controller!;
        Fight(game, attacker, bearer, BlockLegality.CanBlock(blocker, bearer, out _) ? [blocker] : []);
        var count = -1;
        var blocked = false;
        AtPriority(game, attacker, Blocks, () =>
        {
            count = RingFirings(game).Length;
            blocked = game.Game.Combat!.BlockersOf(bearer).Contains(blocker);
        });

        await game.RunTurnAsync(attacker);

        game.Alice.Ring!.RingBearer.Should().BeNull("CR 701.54a and 400.7");
        game.Alice.Ring.IsRingBearer(bearer).Should().BeFalse();
        bearer.GetEffectiveSupertypes().Should().NotContain(CardSupertype.Legendary);
        blocked.Should().BeTrue("the former bearer has no Ring blocking restriction");
        count.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDesignationDoesNotCopyButTokenBlockersHaveTheirOwnFirings(bool tokenBlockers)
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 4, 9);
        Tempt(game, bearer, 3);
        var first = Body(game, game.Bob, "First blocker", 1, 6);
        var second = TokenFactory.CreateCopies(first, game.Bob, zones: game.Services.Zones).Single();
        var attacker = tokenBlockers ? bearer
            : TokenFactory.CreateCopies(bearer, game.Alice, zones: game.Services.Zones).Single();
        attacker.ClearSummoningSickness();
        if (tokenBlockers) first.MarkAsToken();
        Fight(game, game.Alice, attacker, first, second);
        var count = -1;
        AtPriority(game, game.Alice, Blocks, () => count = RingFirings(game).Length);
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        await game.RunTurnAsync(game.Alice);

        count.Should().Be(tokenBlockers ? 2 : 0);
        if (tokenBlockers) sacrifices.Select(e => e.SacrificedCard).Should().BeEquivalentTo(new[] { first, second });
        else game.Alice.Ring!.IsRingBearer(attacker).Should().BeFalse("CR 701.54b");
    }

    [Fact]
    public async Task TheBlockersControllerAtEndOfCombatSacrificesIt()
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 4, 9);
        var blocker = Body(game, game.Bob, "Blocker", 1, 6);
        Tempt(game, bearer, 3);
        Fight(game, game.Alice, bearer, blocker);
        AtPriority(game, game.Alice, Damage, () => blocker.SetController(game.Carol));
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        await game.RunTurnAsync(game.Alice);

        var sacrifice = sacrifices.Should().ContainSingle().Which;
        sacrifice.SacrificingPlayer.Should().BeSameAs(game.Carol);
        sacrifice.SacrificedCard.Should().BeSameAs(blocker);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(blocker);
    }

    [Fact]
    public async Task TwoFlankingInstancesFireForEveryPairAndBushidoFiresOnce()
    {
        using var game = NewGame();
        var attacker = (Permanent)game.Place(game.Alice, "Kitsune Blademaster");
        var first = Body(game, game.Bob, "First blocker", 1, 6);
        var second = Body(game, game.Bob, "Second blocker", 1, 6);
        var third = new Creature("Put blocking", "{1}", 1, 6);
        EffectDef.GrantKeywords.GrantTo(attacker, "flanking");
        EffectDef.GrantKeywords.GrantTo(attacker, "flanking");
        Fight(game, game.Alice, attacker, first, second);
        var flanking = new List<ICard?>();
        var bushido = 0;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is not TriggeredAbility trigger) return;
            if (trigger.KeywordName == "Flanking") flanking.Add(trigger.TriggeringObject?.Card);
            if (trigger.KeywordName == "Bushido") bushido++;
        });
        AtPriority(game, game.Alice, Blocks, () =>
        {
            game.Enter(game.Bob, third);
            EntersAttacking.Block(third, attacker);
        });

        await game.RunTurnAsync(game.Alice);

        flanking.Should().BeEquivalentTo(new ICard[] { first, first, second, second, third, third });
        bushido.Should().Be(1, "CR 509.3c and 702.45a");
    }
}
