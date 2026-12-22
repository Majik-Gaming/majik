using System.Text.Json;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Grothama, All-Devouring, the printed card: other creatures have "Whenever this creature attacks, you may have it
/// fight Grothama" (CR 201.5a, 603.3a, 603.5, 701.14), and as it leaves, each player draws by the damage their sources
/// dealt to it this turn (CR 603.10a, 608.2h).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class GrothamaInAGameTests
{
    private const string Grothama = "Grothama, All-Devouring";

    private static TestSeat Stocked() => new(Deck: [.. Enumerable.Repeat("Island", 20)]);

    private static TestGame FourSeats() => new(Stocked(), Stocked(), Stocked(), dave: Stocked());

    private static Permanent Put(TestGame game, Player player, string name = Grothama)
    {
        var card = (Permanent)game.Place(player, name);
        game.CheckStateBasedActions();
        return card;
    }

    private static TriggeredAbility[] Stacked(TestGame game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();

    private static ObjectRef? GranterOf(TriggeredAbility firing) =>
        (firing.Program as TriggerProgram.FrameProgram)?.Granter;

    private static void Attack(TestGame game, Permanent attacker, Player defender)
    {
        using var scope = game.Game.EnterScope();
        game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)attacker, defender));
        game.Services.Triggers.PutPendingTriggersOnStack(attacker.Controller!);
    }

    private static int[] Hands(TestGame game) => [.. game.Players.Select(seat => seat.Zones.Hand.CardsView.Count)];

    private static void Silence(TestGame game, ObjectFilter filter) => Register(game, filter,
        new LayerPart.Abilities(AbilityChange.RemoveAll), Layer.Abilities);

    private static void Register(TestGame game, ObjectFilter filter, LayerPart part, Layer layer)
    {
        using var scope = game.Game.EnterScope();
        var source = (Permanent)game.Place(game.Alice, "Island");
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(filter), part), layer, source));
        game.CheckStateBasedActions();
    }

    // CR 109.5, 603.3a, 603.5. A real attack: Bob's creature attacks a third player, and Bob, not Grothama's controller, is
    // asked. CR 701.14a: each deals damage equal to its power.
    [Fact]
    [Validates(Grothama, 1)]
    public async Task TheAttackersControllerIsAskedAndTheCreaturesFight()
    {
        using var game = FourSeats();
        var (alice, bob, carol) = (game.Players[0], game.Players[1], game.Players[2]);
        var grothama = Put(game, alice);
        var bear = Put(game, bob, "Grizzly Bears");
        var marked = -1;
        game.Script(bob).QueueAttackers(new CombatPlan([new AttackerDeclaration((Creature)bear, carol)]));
        game.Script(bob).QueueYesNo(true);
        game.Services.EventBus.Subscribe<KeywordActionEvent>(_ => marked = grothama.MarkedDamage);

        await game.RunTurnAsync(bob);

        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(2, marked);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task AnyPlayersCreatureHasTheAbilityAndItsControllerMayDecline(int seat)
    {
        using var game = FourSeats();
        var grothama = Put(game, game.Players[0]);
        var bear = Put(game, game.Players[seat], "Grizzly Bears");

        Attack(game, bear, game.Players[2]);
        var firing = Assert.Single(Stacked(game));
        Assert.Same(game.Players[seat], firing.Controller);
        Assert.Empty(firing.TargetRequests);
        Assert.Equal(grothama.Ref, GranterOf(firing));
        game.Script(game.Players[seat]).QueueYesNo(false);
        await game.ResolveAsync();

        Assert.Equal(0, grothama.MarkedDamage);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
    }

    [Fact]
    public void GrothamaDoesNotGiveItselfTheAbilityAndItEntersWithoutALaterCreatureMissingIt()
    {
        using var game = new TestGame();
        var grothama = Put(game, game.Alice);
        Attack(game, grothama, game.Bob);
        Assert.Empty(Stacked(game));

        // CR 611.3a: a creature that comes later has it, a token too, and a copy of the bearer has it once.
        var later = Put(game, game.Bob, "Grizzly Bears");
        Permanent token;
        using (game.Game.EnterScope())
            token = TokenFactory.CreateCopies(later, game.Bob, 1, game.Services.Zones).Single();
        game.CheckStateBasedActions();
        Assert.Single(later.Abilities.OfType<ITriggeredAbility>());
        Assert.Single(token.Abilities.OfType<ITriggeredAbility>());
        Assert.DoesNotContain(grothama.Abilities.OfType<TriggeredAbility>(),
            ability => (ability.Program as TriggerProgram.FrameProgram)?.Granter is not null);
    }

    // CR 115.10: the fight names Grothama and targets nothing.
    [Fact]
    public async Task ShroudDoesNotStopTheFight()
    {
        using var game = new TestGame();
        var grothama = Put(game, game.Bob);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope())
            game.Services.Effects.Register(AbilityEffects.PermanentsHave(grothama, ObjectFilter.Is(CardType.Creature),
                GrantedAbility.Keyword("Shroud")));
        game.CheckStateBasedActions();
        Assert.True(grothama.HasEffectiveKeyword("Shroud"));

        Attack(game, bear, game.Bob);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(2, grothama.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
    }

    // CR 400.7, 701.14b: nothing happens if either has left or is no creature, and nothing is asked.
    [Theory]
    [InlineData("granter gone")]
    [InlineData("granter blinked")]
    [InlineData("granter no creature")]
    [InlineData("bearer gone")]
    [InlineData("bearer blinked")]
    [InlineData("bearer no creature")]
    public async Task NothingHappensWhenEitherIsNoLongerThatCreature(string what)
    {
        using var game = new TestGame();
        var grothama = Put(game, game.Bob);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        Attack(game, bear, game.Bob);
        var subject = what.StartsWith("granter", StringComparison.Ordinal) ? grothama : bear;

        if (what.EndsWith("gone", StringComparison.Ordinal)) game.Leave(subject, ZoneType.Exile);
        else if (what.EndsWith("blinked", StringComparison.Ordinal))
        {
            game.Leave(subject, ZoneType.Exile);
            game.Enter(subject.Owner!, (Card)subject);
        }
        else
        {
            var filter = ObjectFilter.Is(CardType.Creature) & (ReferenceEquals(subject, grothama)
                ? !ObjectFilter.YouControl : ObjectFilter.YouControl);
            Register(game, filter, new LayerPart.Type(TypeChange.Remove(types: [CardType.Creature])), Layer.Type);
        }
        game.CheckStateBasedActions();
        // An unqueued yes or no is answered yes, so a fight that were offered would show.
        await game.ResolveAsync();

        Assert.Equal(0, grothama.MarkedDamage);
        Assert.Equal(0, bear.MarkedDamage);
    }

    // CR 201.5a: the same object whoever controls it.
    [Fact]
    public async Task AStolenGrothamaIsStillFought()
    {
        using var game = new TestGame();
        var grothama = Put(game, game.Bob);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        Attack(game, bear, game.Bob);
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.Gain(grothama, game.Alice));
        game.CheckStateBasedActions();
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(2, grothama.MarkedDamage);
    }

    // CR 113.7a: the ability on the stack no longer needs the creature, or Grothama, to have abilities.
    [Fact]
    public async Task LosingAllAbilitiesAfterwardDoesNotStopTheTrigger()
    {
        using var game = new TestGame();
        var grothama = Put(game, game.Bob);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        Attack(game, bear, game.Bob);
        Silence(game, ObjectFilter.Is(CardType.Creature));
        Assert.Empty(bear.Abilities.OfType<ITriggeredAbility>());

        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(2, grothama.MarkedDamage);
    }

    [Fact]
    public void AGrothamaWithNoAbilitiesGivesNoTrigger()
    {
        using var game = new TestGame();
        var grothama = Put(game, game.Bob);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        Silence(game, ObjectFilter.Is(CardType.Creature) & !ObjectFilter.YouControl);

        Attack(game, bear, game.Bob);

        Assert.Empty(Stacked(game));
    }

    // CR 201.5a, 113.2c: two granters give two triggers, each naming its own.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoOfThemGiveTwoTriggersEachNamingItsOwn(bool second)
    {
        using var game = FourSeats();
        var one = Put(game, game.Players[1]);
        var two = Put(game, game.Players[2]);
        var bear = Put(game, game.Players[0], "Grizzly Bears");

        Attack(game, bear, game.Players[3]);

        var granters = Stacked(game).Select(GranterOf).ToArray();
        Assert.Equal(2, granters.Length);
        Assert.Contains((ObjectRef?)one.Ref, granters);
        Assert.Contains((ObjectRef?)two.Ref, granters);
        var top = granters[^1] == one.Ref ? one : two;
        if (second) game.Script(game.Players[0]).QueueYesNo(false);
        game.Script(game.Players[0]).QueueYesNo(true);
        await game.ResolveAsync();
        var fought = second ? (ReferenceEquals(top, one) ? two : one) : top;

        // The bear dies to the first fight it takes, so the other Grothama is never touched.
        Assert.Equal(2, fought.MarkedDamage);
        Assert.Equal(0, (ReferenceEquals(fought, one) ? two : one).MarkedDamage);
    }

    // CR 707.2: a token copy of Grothama gives its own trigger.
    [Fact]
    public void ACopyOfGrothamaGivesATriggerNamingTheCopy()
    {
        using var game = new TestGame(carol: new());
        var grothama = Put(game, game.Bob);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = TokenFactory.CreateCopies(grothama, game.Carol, 1, game.Services.Zones).Single();
        var bear = Put(game, game.Alice, "Grizzly Bears");

        Attack(game, bear, game.Bob);

        var granters = Stacked(game).Select(GranterOf).ToArray();
        Assert.Equal(2, granters.Length);
        Assert.Contains((ObjectRef?)grothama.Ref, granters);
        Assert.Contains((ObjectRef?)copy.Ref, granters);
    }

    // Three 3/3 attackers take Grothama down on the third fight; the fourth has nothing to fight. Bob then draws by the
    // damage its sources dealt (CR 603.10a, 121.2c), and no one else does.
    [Fact]
    [Validates(Grothama, 1)]
    [Validates(Grothama, 2)]
    public async Task AttackersFightItToDeathAndTheirControllerDrawsByTheDamage()
    {
        using var game = FourSeats();
        var grothama = Put(game, game.Players[0]);
        var giants = Enumerable.Range(0, 4).Select(_ => Put(game, game.Players[1], "Hill Giant")).ToArray();
        var before = Hands(game);
        using (game.Game.EnterScope())
        {
            foreach (var giant in giants)
                game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)giant, game.Players[2]));
            game.Services.Triggers.PutPendingTriggersOnStack(game.Players[1]);
        }
        Assert.Equal(4, Stacked(game).Length);
        for (var i = 0; i < 3; i++) game.Script(game.Players[1]).QueueYesNo(true);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, grothama.Zone);
        Assert.Equal([before[0], before[1] + 9, before[2], before[3]], Hands(game));
        Assert.Equal(1, giants.Count(giant => giant.Zone == ZoneType.Battlefield));
    }

    // CR 800.4a.
    [Fact]
    public async Task AConcedingAttackersTriggerLeavesTheStack()
    {
        using var game = FourSeats();
        var grothama = Put(game, game.Players[0]);
        var bear = Put(game, game.Players[1], "Grizzly Bears");
        Attack(game, bear, game.Players[2]);

        _ = game.Game.ConcedeWhenNextChecked(game.Players[1]);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Assert.Empty(Stacked(game));
        Assert.Equal(0, grothama.MarkedDamage);
    }

    // The bot takes a fight that kills Grothama or costs it nothing, and no other.
    [Theory]
    [InlineData("Grizzly Bears", false, 0, false)] // dies and does not kill
    [InlineData("Typhoid Rats", false, 0, true)]   // deathtouch kills
    [InlineData("Darksteel Myr", false, 0, false)] // no power to deal
    [InlineData("Grizzly Bears", false, 6, true)]  // two more damage is lethal
    [InlineData("Typhoid Rats", true, 0, false)]   // its own Grothama
    public void TheOfferSaysWhetherTheFightIsGoodForTheAttacker(string attacker, bool own, int damage, bool good)
    {
        using var game = new TestGame();
        var grothama = Put(game, own ? game.Alice : game.Bob);
        var bearer = Put(game, game.Alice, attacker);
        if (damage > 0)
        {
            using var dealing = game.Game.EnterScope();
            DamageFunnel.Deal(grothama, damage, Put(game, game.Alice, "Grizzly Bears"));
        }
        Attack(game, bearer, game.Bob);

        var firing = Assert.Single(Stacked(game));
        var fight = ((TriggerProgram.FrameProgram)firing.Program!).Frame.OptionalFight!;
        using var scope = game.Game.EnterScope();
        var intent = fight.IntentFor(new(new(bearer), new(grothama)), game.Alice);

        Assert.Equal(good, BaselineAnswers.YesByIntent(intent));
    }

    // CR 702.12b, 704.5g. An indestructible attacker loses nothing by the fight; an indestructible Grothama is not killed.
    [Theory]
    [InlineData("Grizzly Bears", true, true)]
    [InlineData("Typhoid Rats", false, false)]
    public void TheOfferReadsIndestructible(string attacker, bool attackerHasIt, bool good)
    {
        using var game = new TestGame();
        var grothama = Put(game, game.Bob);
        var bearer = Put(game, game.Alice, attacker);
        using (game.Game.EnterScope())
            game.Services.Effects.Register(AbilityEffects.PermanentsHave(grothama,
                attackerHasIt ? !ObjectFilter.YouControl : ObjectFilter.YouControl, GrantedAbility.Keyword("Indestructible")));
        game.CheckStateBasedActions();
        Attack(game, bearer, game.Bob);

        var fight = ((TriggerProgram.FrameProgram)Assert.Single(Stacked(game)).Program!).Frame.OptionalFight!;
        using var scope = game.Game.EnterScope();

        Assert.Equal(good, BaselineAnswers.YesByIntent(fight.IntentFor(new(new(bearer), new(grothama)), game.Alice)));
    }

    // CR 702.2b, 702.15b, 701.14a. A creature with deathtouch and lifelink: both apply to damage dealt by a fight.
    [Fact]
    public async Task DeathtouchAndLifelinkApplyInTheFight()
    {
        using var game = FourSeats();
        var bob = game.Players[1];
        var grothama = Put(game, game.Players[0]);
        var nighthawk = Put(game, bob, "Vampire Nighthawk");
        var (life, before) = (bob.LifeTotal, Hands(game));
        Attack(game, nighthawk, game.Players[2]);
        game.Script(bob).QueueYesNo(true);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, grothama.Zone);
        Assert.Equal(ZoneType.Graveyard, nighthawk.Zone);
        Assert.Equal(life + 2, bob.LifeTotal);
        Assert.Equal([before[0], before[1] + 2, before[2], before[3]], Hands(game));
    }

    // CR 508.4: a creature put onto the battlefield attacking was not declared, so it has not attacked.
    [Fact]
    public async Task ACreaturePutOntoTheBattlefieldAttackingDoesNotTrigger()
    {
        using var game = FourSeats();
        var (bob, carol) = (game.Players[1], game.Players[2]);
        Put(game, game.Players[0]);
        var garrison = Put(game, bob, "Hanweir Garrison");
        var asked = 0;
        game.Script(bob).OtherOptionalAnswer = () => { asked++; return false; };
        game.Script(bob).QueueAttackers(new CombatPlan([new AttackerDeclaration((Creature)garrison, carol)]));

        await game.RunTurnAsync(bob);

        Assert.Equal(3, bob.Zones.Battlefield.CardsView.OfType<Creature>().Count());
        Assert.Equal(1, asked);
    }

    // CR 603.3, 201.5a. Three attackers and two Grothamas: six triggers, waiting or on the stack, fight the same Grothamas
    // in a copy of the game and in a copy of that copy as they do in the game.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyAndItsCopyKeepEachOfSeveralTriggersGranter(bool stacked)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(314));
        using var game = FourSeats();
        var alice = game.Players[0];
        Permanent[] grothamas = [Put(game, game.Players[1]), Put(game, game.Players[2])];
        var bears = Enumerable.Range(0, 3).Select(_ => Put(game, alice, "Grizzly Bears")).ToArray();
        using (game.Game.EnterScope())
        {
            foreach (var bear in bears)
                game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bear, game.Players[3]));
            if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(alice);
        }
        var fork = Copy(game.Players, game.Services.Stack);
        var nested = Copy(fork.Game.Players, fork.State.Stack);
        game.Script(alice).OtherOptionalAnswer = () => true;

        await game.ResolveAsync();

        var marked = grothamas.Select(grothama => grothama.MarkedDamage).ToArray();
        Assert.Equal(6, marked.Sum());
        foreach (var copy in new[] { nested, fork })
        {
            using (copy.Driver.Open())
                for (var round = 0; round < 12 && copy.Game.Services.Stack.Count + copy.Game.Services.Triggers.PendingCount > 0; round++)
                    await copy.Driver.PriorityRoundAsync();
            Assert.Equal(marked, grothamas.Select(grothama => ((Permanent)copy.State.CardMap[grothama.InstanceId]).MarkedDamage));
        }

        static SandboxGame Copy(IReadOnlyList<Player> seats, Majik.Core.Stack.Stack? stack) => SandboxGame.From(seats, new GameRandom(5),
            _ => new ScriptedAgent { PlainAnswers = true, OtherOptionalAnswer = () => true }, liveStack: stack,
            cardRepo: Majik.Core.CardData.EmbeddedCardRepository.Shared);
    }

    // CR 603.3, 113.7a. A copy of the game, and a copy of that copy, fight their own Grothama. The bot answers there, taking
    // the Rats' fight and declining the Bears'.
    [Theory]
    [InlineData("Typhoid Rats", false, true)]
    [InlineData("Typhoid Rats", true, true)]
    [InlineData("Grizzly Bears", true, false)]
    public async Task AForkAndItsForkResolveTheGrantedTrigger(string attacker, bool stacked, bool fights)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(311));
        using var game = new TestGame();
        var grothama = Put(game, game.Bob);
        var bearer = Put(game, game.Alice, attacker);
        using (game.Game.EnterScope())
        {
            game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bearer, game.Bob));
            if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        }
        var fork = Fork(game.Players, game.Services.Stack);
        var child = Fork(fork.Game.Players, fork.State.Stack);

        foreach (var copy in new[] { child, fork })
        {
            await Settle(copy);
            var copied = (Permanent)copy.State.CardMap[grothama.InstanceId];
            Assert.Equal(fights ? ZoneType.Graveyard : ZoneType.Battlefield, copied.Zone);
            Assert.Equal(0, copied.MarkedDamage);
        }
        Assert.Equal(ZoneType.Battlefield, grothama.Zone);

        static SandboxGame Fork(IReadOnlyList<Player> seats, Majik.Core.Stack.Stack? stack) =>
            SandboxGame.From(seats, new GameRandom(3), _ => new DeterministicBotAgent(), liveStack: stack,
                cardRepo: Majik.Core.CardData.EmbeddedCardRepository.Shared);

        static async Task Settle(SandboxGame fork)
        {
            using (fork.Driver.Open())
                for (var round = 0; round < 8 && fork.Game.Services.Stack.Count + fork.Game.Services.Triggers.PendingCount > 0; round++)
                    await fork.Driver.PriorityRoundAsync();
        }
    }

    // A save is a command log. With the granted trigger on the stack and with the offer waiting, and with the leaves
    // trigger on the stack, a restored game plays to the same end.
    [Fact]
    public async Task ASavedGameReplaysTheGrantedTriggerAndTheDraws()
    {
        var table = Position();
        using var facade = table.Facade;
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Typhoid Rats");
        var grothama = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Grothama);
        GameSnapshot? triggered = null, offered = null, leaving = null;
        table.Observe = prompt =>
        {
            var top = (facade.LiveStack.CurrentlyResolving ?? facade.LiveStack.Top) as TriggeredAbility;
            if (top is null) return;
            if (ReferenceEquals(top.Source, grothama)) leaving ??= facade.SaveSnapshot();
            else if (prompt.ExpectedKinds.Contains("ChooseYesNoCommand")) offered ??= facade.SaveSnapshot();
            else triggered ??= facade.SaveSnapshot();
        };
        var drawn = 0;
        facade.EventBus.Subscribe<CardDrawnEvent>(draw => drawn += draw.Player.Id == table.Alice.Id ? 1 : 0);
        table.AttackAnswer = prompt =>
        {
            if (attacker.Zone != ZoneType.Battlefield || prompt.PlayerId != table.Alice.Id) return null;
            return new([new(attacker.InstanceId, table.Bob.Id)]);
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, grothama.Zone);
        // Her Rats dealt it one damage; the cleanup step discards after the draw.
        Assert.Equal(1, drawn);
        Assert.NotNull(triggered);
        Assert.NotNull(offered);
        Assert.NotNull(leaving);
        foreach (var saved in new[] { triggered!, offered!, leaving! })
        {
            var replay = await GameFacade.FromSnapshot(
                JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!, () => Position().Facade)
                .WaitAsync(HangGuard.Bound);
            using (replay)
            {
                var top = Assert.IsType<TriggeredAbility>(replay.LiveStack.CurrentlyResolving ?? replay.LiveStack.Top);
                if (saved != leaving)
                    {
                    var restored = (Permanent)replay.Seats[1].Zones.Battlefield.CardsView.Single(card => card.Name == Grothama);
                    Assert.Equal((ObjectRef?)restored.Ref, (top.Program as TriggerProgram.FrameProgram)?.Granter);
                }
            }
        }

        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: ["Typhoid Rats"]), new Seat(Battlefield: [Grothama]));
            table.KeepOpeningHands = true;
            return table;
        }
    }

    // CR 608.2d, 701.14b, 400.7. Grothama changes after the question was asked and before it is answered.
    [Theory]
    [InlineData("left")]
    [InlineData("blinked")]
    [InlineData("no creature")]
    public async Task NothingHappensWhenGrothamaChangesWhileTheQuestionIsOpen(string what)
    {
        using var game = new TestGame();
        var grothama = Put(game, game.Bob);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        var asked = 0;
        game.Script(game.Alice).OtherOptionalAnswer = () =>
        {
            asked++;
            if (what == "no creature")
                Register(game, ObjectFilter.Is(CardType.Creature) & !ObjectFilter.YouControl,
                    new LayerPart.Type(TypeChange.Remove(types: [CardType.Creature])), Layer.Type);
            else
            {
                game.Leave(grothama, ZoneType.Exile);
                if (what == "blinked") game.Enter(game.Bob, grothama);
            }
            return true;
        };
        Attack(game, bear, game.Bob);

        await game.ResolveAsync();

        Assert.Equal(1, asked);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(0, bear.MarkedDamage);
        Assert.Equal(0, grothama.MarkedDamage);
    }

    // CR 603.3, 201.5a. At four seats the search bot answers in a copy of the game, for each trigger by the Grothama it
    // names: never its own side's, and another player's when the fight kills it.
    [Theory]
    [InlineData("Typhoid Rats", true)]
    [InlineData("Grizzly Bears", false)]
    public async Task ASearchBotAnswersEachTriggerByTheGrothamaItNames(string attacker, bool fights)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(312));
        using var game = FourSeats();
        var (alice, bob, carol) = (game.Players[0], game.Players[1], game.Players[2]);
        var own = Put(game, alice);
        var theirs = Put(game, bob);
        var bearer = Put(game, alice, attacker);
        Attack(game, bearer, carol);
        Assert.Equal(2, Stacked(game).Length);

        SearchAgent? search = null;
        var copy = SandboxGame.From(game.Players, new GameRandom(3),
            seat => seat.Id == alice.Id ? search = new SearchAgent(seat) : new DeterministicBotAgent(),
            liveStack: game.Services.Stack, cardRepo: Majik.Core.CardData.EmbeddedCardRepository.Shared);
        using (copy.Driver.Open())
            for (var round = 0; round < 4 && copy.Game.Services.Stack.Count > 0; round++)
                await PassingAsTheSearchDoes(search!, () => copy.Driver.PriorityRoundAsync());

        Assert.Equal(0, copy.Game.Services.Stack.Count);
        Assert.Equal(ZoneType.Battlefield, ((Permanent)copy.State.CardMap[own.InstanceId]).Zone);
        Assert.Equal(0, ((Permanent)copy.State.CardMap[own.InstanceId]).MarkedDamage);
        Assert.Equal(fights ? ZoneType.Graveyard : ZoneType.Battlefield, ((Permanent)copy.State.CardMap[theirs.InstanceId]).Zone);
        Assert.Equal(fights ? ZoneType.Graveyard : ZoneType.Battlefield, ((Permanent)copy.State.CardMap[bearer.InstanceId]).Zone);
    }

    // A search agent stops at its seat's priority until the search gives it a move; the offer it answers itself. Each
    // stop is asked for before the game runs on to it. Bounded, so a stop fails the test.
    private static async Task PassingAsTheSearchDoes(SearchAgent search, Func<Task> play)
    {
        var stop = search.NextDecisionAsync();
        var round = play();
        for (var stops = 0; await Task.WhenAny(round, stop).WaitAsync(HangGuard.Bound) != round; stops++)
        {
            Assert.True(stops < 20, "the search seat was stopped more often than a priority round of two triggers allows");
            var decision = await stop;
            stop = search.NextDecisionAsync();
            // CR 117.3d: a priority decision offers the pass first.
            search.SupplyMove(decision.LegalMoves[0]);
        }
        await round;
    }

    // CR 201.5a. A save is a command log. With a Grothama on each side, saved with both granted triggers on the stack and
    // again with the question open, each restored game plays to the same end and the same Grothama takes the damage.
    // Nothing here can be taken back: no prompt offers it (CR 732.1 reverses only a cast or an activation).
    [Fact]
    public async Task ASaveWithTwoGrothamasPlaysOnToTheSameEnd()
    {
        var table = Position();
        using var facade = table.Facade;
        GameSnapshot? triggered = null, offered = null;
        var damaged = Recorded(facade);
        table.Observe = prompt =>
        {
            if ((facade.LiveStack.CurrentlyResolving ?? facade.LiveStack.Top) is not TriggeredAbility top) return;
            if (!prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
            {
                if (facade.LiveStack.Count == 2) triggered ??= Save(prompt);
            }
            else if (table.YesNoAnswer = FightsBobs(facade, top)) offered ??= Save(prompt);

            GameSnapshot Save(PromptDto open)
            {
                Assert.DoesNotContain(nameof(CancelCastCommand), open.ExpectedKinds);
                return JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;
            }
        };
        table.AttackAnswer = prompt => prompt.PlayerId == table.Alice.Id && table.Alice.Zones.Battlefield.CardsView
            .SingleOrDefault(card => card.Name == "Grizzly Bears") is { } bears
                ? new([new(bears.InstanceId, table.Bob.Id)])
                : null;

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.NotNull(triggered);
        Assert.NotNull(offered);
        Assert.Equal(["Bob's Grothama, All-Devouring 2"], damaged.Where(hit => hit.Contains(Grothama, StringComparison.Ordinal)));
        var end = End(facade);

        foreach (var saved in new[] { triggered!, offered! })
        {
            var prompts = new List<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
                onFacadeCreated: restored => restored.SubscribePrompts(prompt => { lock (prompts) prompts.Add(prompt); }))
                .WaitAsync(HangGuard.Bound);
            var replayed = Recorded(replay);
            var run = replay.FullGameTask!;
            PromptDto? open;
            lock (prompts) open = prompts[^1];
            while (!run.IsCompleted)
            {
                GameCommand answer = open.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))
                    ? new ChooseYesNoCommand(FightsBobs(replay, (TriggeredAbility)replay.LiveStack.CurrentlyResolving!))
                    : SnapshotReplayTests.NextCommand(replay, open);
                await replay.SubmitAsync(answer with { PlayerId = open.PlayerId }).WaitAsync(HangGuard.Bound);
                lock (prompts) open = prompts[^1];
            }
            await run.WaitAsync(HangGuard.Bound);

            Assert.Equal(damaged, replayed);
            Assert.Equal(end, End(replay));
        }

        // The fingerprint names each card by its id, so every build of the position takes the same ids.
        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(313));
            var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", Grothama]), new Seat(Battlefield: [Grothama]));
            table.KeepOpeningHands = true;
            return table;
        }

        static bool FightsBobs(GameFacade game, TriggeredAbility firing) =>
            GranterOf(firing) == ((Permanent)game.Seats[1].Zones.Battlefield.CardsView.Single(card => card.Name == Grothama)).Ref;

        static List<string> Recorded(GameFacade game)
        {
            var hits = new List<string>();
            game.EventBus.Subscribe<DamageDealtEvent>(hit =>
                hits.Add($"{hit.TargetCard?.Controller?.Name}'s {hit.TargetCard?.Name} {hit.Amount}"));
            return hits;
        }

        static string End(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack,
            game.Game.Services.Triggers.PendingCount, includeStackIdentity: true);
    }
}
