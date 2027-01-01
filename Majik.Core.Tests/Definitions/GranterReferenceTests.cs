using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// A quoted trigger names the object that granted it (CR 201.5a): that very object, while it is on the battlefield
/// (CR 400.7), in the game and in every copy of it.
/// </summary>
public sealed class GranterReferenceTests
{
    private static TriggeredAbilityDef CounterOnGranter() => new(new TriggerDef.AttacksSelf(),
        new EffectDef.PutCounters(new Affected.Granter(), CounterType.PlusOnePlusOne, 1));

    private static CardDefinition Captain(TriggeredAbilityDef quoted) =>
        CardDefinition.Creature("Fixture Captain", "{2}{R}", 1, 1)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other),
                new LayerPart.Abilities(AbilityChange.Add(quoted)))))
            .Build();

    private static Permanent Granter(TestGame table, Player player, TriggeredAbilityDef? quoted = null)
    {
        var card = (Permanent)table.Place(player,
            (Card)DefinitionBuild.Build(Captain(quoted ?? CounterOnGranter()), player));
        table.CheckStateBasedActions();
        return card;
    }

    private static Permanent Bear(TestGame table, Player player)
    {
        var bear = (Permanent)table.Place(player, "Grizzly Bears");
        table.CheckStateBasedActions();
        return bear;
    }

    private static int Counters(Permanent card) => card.Counters.Count(CounterType.PlusOnePlusOne);

    private static void Attack(TestGame table, Permanent attacker, Player defender)
    {
        table.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)attacker, defender));
        table.Services.Triggers.PutPendingTriggersOnStack(attacker.Controller!);
    }

    private static TriggeredAbility[] Stacked(TestGame table) =>
        table.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();

    private static ObjectRef? GranterOf(TriggeredAbility firing) =>
        (firing.Program as TriggerProgram.FrameProgram)?.Granter;

    // CR 201.5a, 113.2c: each granter's instance names that granter, though both have one name and different controllers.
    [Fact]
    public async Task EachOfTwoGrantersOfOneNameIsNamedByItsOwnTrigger()
    {
        using var table = new TestGame(carol: new(), dave: new());
        var (bob, carol) = (table.Bob, table.Carol);
        Permanent[] granters = [Granter(table, bob), Granter(table, carol)];
        var bear = Bear(table, table.Alice);
        // Each granter also has the other's ability, and the bear has both.
        Attack(table, bear, table.Players[3]);

        Stacked(table).Select(GranterOf).Should().BeEquivalentTo(granters.Select(g => (ObjectRef?)g.Ref));
        await table.ResolveAsync();

        granters.Select(Counters).Should().Equal(1, 1);
        Counters(bear).Should().Be(0);
    }

    [Theory]
    [InlineData("blinked")]
    [InlineData("died")]
    [InlineData("stolen")]
    [InlineData("silenced")]
    public async Task WhatHappensToTheGranterWhileTheTriggerIsOnTheStack(string what)
    {
        using var table = new TestGame();
        var (alice, bob) = (table.Alice, table.Bob);
        var granter = Granter(table, alice);
        var bear = Bear(table, alice);
        var before = granter.Ref;
        Attack(table, bear, bob);

        if (what == "blinked")
        {
            table.Leave(granter, ZoneType.Exile);
            table.Enter(alice, (Card)granter);
        }
        else if (what == "died") table.Leave(granter, ZoneType.Graveyard);
        else if (what == "stolen") table.Services.Effects.Register(ControlEffects.Gain(granter, bob));
        else Silence(table, granter);
        table.CheckStateBasedActions();
        await table.ResolveAsync();

        // CR 400.7: a blinked granter is a new object; a stolen or silenced one is the same.
        Counters(granter).Should().Be(what is "stolen" or "silenced" ? 1 : 0);
        Counters(bear).Should().Be(0);
        if (what != "blinked") return;
        granter.Ref.Should().NotBe(before);

        // The next attack's trigger names the new object.
        Attack(table, bear, bob);
        Stacked(table).Select(GranterOf).Should().Equal(granter.Ref);
        await table.ResolveAsync();
        Counters(granter).Should().Be(1);
    }

    // CR 613.1f, 613.8a: a granter that loses its abilities first gives none.
    [Fact]
    public void ASilencedGranterGivesNoTrigger()
    {
        using var table = new TestGame();
        var granter = Granter(table, table.Alice);
        var bear = Bear(table, table.Alice);
        Silence(table, granter);
        table.CheckStateBasedActions();

        Attack(table, bear, table.Bob);

        Stacked(table).Should().BeEmpty();
    }

    private static void Silence(TestGame table, Permanent granter) => table.Services.Effects.Register(
        new DefinedStaticEffect(ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            new LayerPart.Abilities(AbilityChange.RemoveAll)), Layer.Abilities,
            (Permanent)table.Place(table.Alice, (Card)DefinitionBuild.Build(
                CardDefinition.Artifact("Fixture Silencer", "{1}").Build(), table.Alice))));

    // CR 201.5a, 707.2: a copy of the granter gives its own trigger naming itself, under whatever name; a creature that
    // only shares the printed name is never affected. It is still that object once it stops being a copy.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGranterIsNamedByItsOwnTrigger(bool endsFirst)
    {
        using var table = new TestGame();
        var (alice, bob) = (table.Alice, table.Bob);
        var granter = Granter(table, alice);
        var copier = Bear(table, alice);
        var bear = Bear(table, alice);
        var namesake = (Permanent)table.Place(alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Captain", "{1}", 1, 1).Build(), alice));
        var copy = CopyEffects.RegisterCopy(table.Services.Effects, copier, granter,
            except: new CopyExceptions(Name: "Fixture Deserter"));
        table.CheckStateBasedActions();
        copier.Name.Should().NotBe(granter.Name, "it is a copy under another name, was {0}", copier.Name);

        Attack(table, bear, bob);
        Stacked(table).Select(GranterOf).Should().BeEquivalentTo(new ObjectRef?[] { granter.Ref, copier.Ref });
        if (endsFirst) table.Services.Effects.Unregister(copy);
        table.CheckStateBasedActions();
        await table.ResolveAsync();

        (Counters(granter), Counters(copier), Counters(namesake), Counters(bear)).Should().Be((1, 1, 0, 0));
    }

    [Fact]
    public async Task ATokenBearerNamesTheGranter()
    {
        using var table = new TestGame();
        var alice = table.Alice;
        var granter = Granter(table, alice);
        var bear = Bear(table, alice);
        Permanent token;
        using (table.Game.EnterScope())
            token = Majik.Core.Tokens.TokenFactory.CreateCopies(bear, alice, 1, table.Services.Zones).Single();
        table.CheckStateBasedActions();

        Attack(table, token, table.Bob);
        await table.ResolveAsync();

        (Counters(granter), Counters(token)).Should().Be((1, 0));
    }

    private static TriggeredAbilityDef ModalCounter(bool oncePerTurn) => new(new TriggerDef.AttacksSelf(),
        new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Put a +1/+1 counter on the granter.", default,
                new EffectDef.PutCounters(new Affected.Granter(), CounterType.PlusOnePlusOne, 1)),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1))))))
    {
        EachModeOncePerTurn = oncePerTurn,
    };

    // CR 603.3c, 707.10: the mode, the history and a copy of the entry all keep the granter.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AModalTriggerAndItsCopyNameTheGranter(bool oncePerTurn)
    {
        using var table = new TestGame();
        var alice = table.Alice;
        table.Script(alice).QueueModes(0);
        var granter = Granter(table, alice, ModalCounter(oncePerTurn));
        var bear = Bear(table, alice);
        table.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bear, table.Bob));
        await table.Services.Triggers.PutPendingTriggersOnStackAsync(alice,
            table.Players.ToDictionary(p => p, p => (IPlayerAgent)table.Script(p)), table.Context());
        var entry = table.Services.Stack.TargetableEntries().OfType<StackEntry>().Single();

        var copy = OntoTheStack.CopyTriggeredMode(table.Services.Stack, entry, alice, table.Services.EventBus);

        GranterOf(copy).Should().Be(granter.Ref);
        GranterOf(((TriggeredAbility)entry.Object).RebindTo(bear, alice)).Should().Be(granter.Ref);
        GranterOf((TriggeredAbility)entry.Object).Should().Be(granter.Ref);
        await table.ResolveAsync();
        Counters(granter).Should().Be(2);
    }

    // CR 603.5: the program that asks "you may" keeps the granter too. No frame offers such a question yet.
    [Fact]
    public void AnOptionalProgramKeepsTheGranter()
    {
        var named = new ObjectRef(Guid.NewGuid(), 3);

        var program = TriggerProgram.OfFrame(CounterOnGranter(), new OptionalTriggerPrompt("May?", BotIntent.None), named);

        ((TriggerProgram.FrameProgram)program).Granter.Should().Be(named);
        program.Optional.Should().NotBeNull();
    }

    // CR 201.5a: only a grant gives a granter.
    [Fact]
    public void APrintedTriggerHasNoGranterAndAPrintedOneCannotNameAny()
    {
        using var table = new TestGame();
        var printed = CardDefinition.Creature("Fixture Liar", "{1}", 1, 1).WithAbility(CounterOnGranter()).Build();
        var plain = CardDefinition.Creature("Fixture Plain", "{1}", 1, 1)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.AttacksSelf(),
                new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(new QuantityDef.Fixed(1)),
                    new EffectDef.Draw(new QuantityDef.Fixed(1)))))).Build();

        var build = () => DefinitionBuild.Build(printed, table.Alice);
        var grant = () => new EffectDef.GrantQuotedThisTurn(CounterOnGranter(), new Affected.ThisObject());
        var token = () => new EffectDef.CreateCreatureTokens(new QuantityDef.Fixed(1), 1, 1, ManaColor.Green,
            Seq.Of(CardSubtype.Squirrel), default) { Abilities = Seq.Of<FrameDef>(CounterOnGranter()) };
        var dealer = () => new EffectDef.DealDamage(new Affected.TriggeringPlayer(), new QuantityDef.Fixed(1),
            new Affected.Granter());

        build.Should().Throw<Exception>().Which.ToString().Should().Contain("CR 201.5a");
        grant.Should().Throw<ArgumentException>();
        token.Should().Throw<ArgumentException>();
        // CR 608.2h: a dealer that left still deals its damage, and this reference finds only what is on the battlefield.
        dealer.Should().Throw<ArgumentException>();
        var card = (Card)DefinitionBuild.Build(plain, table.Alice);
        GranterOf(card.Abilities.OfType<TriggeredAbility>().Single()).Should().BeNull();
    }

    // The walk finds the reference however deep the instruction holds it.
    [Fact]
    public void ANestedReferenceIsFound()
    {
        var nested = new TriggeredAbilityDef(new TriggerDef.AttacksSelf(), new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.Draw(new QuantityDef.Fixed(1)),
            new EffectDef.Modal(1, 1, Seq.Of(new ModeDef("Draw.", default, new EffectDef.Draw(new QuantityDef.Fixed(1))),
                new ModeDef("Counter.", default,
                    new EffectDef.PutCounters(new Affected.Granter(), CounterType.PlusOnePlusOne, 1)))))));

        nested.NamesGranter.Should().BeTrue();
        CounterOnGranter().NamesGranter.Should().BeTrue();
        new TriggeredAbilityDef(new TriggerDef.AttacksSelf(),
            new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.PlusOnePlusOne, 1))
            .NamesGranter.Should().BeFalse();
    }

    private static SandboxGame Fork(IReadOnlyList<Player> seats, Majik.Core.Stack.Stack? stack) =>
        SandboxGame.From(seats, new GameRandom(1), _ => new DeterministicBotAgent(), liveStack: stack);

    private static async Task Settle(SandboxGame fork)
    {
        using (fork.Driver.Open())
            for (var round = 0; round < 8 && fork.Game.Services.Stack.Count + fork.Game.Services.Triggers.PendingCount > 0; round++)
                await fork.Driver.PriorityRoundAsync();
    }

    private static string Fingerprint(Majik.Core.Game.Game game) => StateFingerprint.Of(game.Players,
        game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    private sealed record Position(TestGame Table, Permanent Granter, Permanent Bear, IDisposable Ids) : IDisposable
    {
        public void Dispose()
        {
            Table.Dispose();
            Ids.Dispose();
        }
    }

    // Bob's granter, Alice's bear attacking Bob: the trigger waits, or is on the stack.
    private static Position Attacked(bool stacked)
    {
        var ids = DeterministicIdScope.Push(new DeterministicIdSource(211));
        var table = new TestGame();
        var granter = Granter(table, table.Bob);
        var bear = Bear(table, table.Alice);
        table.Game.BeginCombat(table.Alice).DeclareAttackers([new((Creature)bear, table.Bob)]);
        table.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bear, table.Bob));
        if (stacked) table.Services.Triggers.PutPendingTriggersOnStack(table.Alice);
        return new(table, granter, bear, ids);
    }

    // CR 113.7a, 603.3: a copy of the game, and a copy of that copy, name their own granter.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AForkAndAForkOfTheForkNameTheirOwnGranter(bool stacked, bool granterLeaves)
    {
        using var position = Attacked(stacked);
        var (table, granter) = (position.Table, position.Granter);
        if (granterLeaves)
        {
            table.Leave(granter, ZoneType.Graveyard);
            table.Services.Effects.SyncAbilityGrants();
        }
        var taken = Fingerprint(table.Game);
        var fork = Fork(table.Players, table.Services.Stack);
        var child = Fork(fork.Game.Players, fork.State.Stack);

        foreach (var copy in new[] { child, fork })
        {
            Fingerprint(copy.Game).Should().Be(taken);
            await Settle(copy);
            Counters((Permanent)copy.State.CardMap[granter.InstanceId]).Should().Be(granterLeaves ? 0 : 1);
            Counters((Permanent)copy.State.CardMap[position.Bear.InstanceId]).Should().Be(0);
        }
        Fingerprint(table.Game).Should().Be(taken);
        Counters(granter).Should().Be(0);

        await table.ResolveAsync();

        Counters(granter).Should().Be(granterLeaves ? 0 : 1);
        Fingerprint(fork.Game).Should().Be(Fingerprint(table.Game));
    }

    // CR 400.7, 603.3: an attack that happens only in a copy of the game triggers for the copy's own granter, also once
    // that granter was blinked there. The game it was taken from is untouched.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAttackMadeInAForkNamesTheForksGranter(bool blinkedInTheFork)
    {
        using var table = new TestGame();
        var granter = Granter(table, table.Bob);
        var bear = Bear(table, table.Alice);
        var before = Fingerprint(table.Game);
        var fork = Fork(table.Players, table.Services.Stack);
        var (theirs, attacker) = ((Permanent)fork.State.CardMap[granter.InstanceId], (Permanent)fork.State.CardMap[bear.InstanceId]);

        using (fork.Driver.Open())
        {
            if (blinkedInTheFork)
            {
                fork.Game.Services.Zones.MoveCard(theirs, ZoneType.Battlefield, ZoneType.Exile, theirs.Owner!);
                fork.Game.Services.Zones.MoveCard(theirs, ZoneType.Exile, ZoneType.Battlefield, theirs.Owner!);
                fork.Game.Services.Effects.SyncAbilityGrants();
            }
            fork.Game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)attacker, theirs.Controller!));
            fork.Game.Services.Triggers.PutPendingTriggersOnStack(attacker.Controller!);
        }
        fork.Game.Services.Stack.GetAll().OfType<TriggeredAbility>().Select(GranterOf).Should().Equal(theirs.Ref);
        (theirs.Ref == granter.Ref).Should().Be(!blinkedInTheFork);
        await Settle(fork);

        (Counters(theirs), Counters(attacker), Counters(granter)).Should().Be((1, 0, 0));
        Fingerprint(table.Game).Should().Be(before);
    }

    // A save is a command log: the same commands give the same game, with the trigger waiting and on the stack. And a
    // copy renamed by seat plays on with the granter it names.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSameCommandsGiveTheSameGameAndARenamedCopyKeepsTheGranter(bool stacked)
    {
        string first;
        using (var one = Attacked(stacked)) first = Fingerprint(one.Table.Game);
        using var position = Attacked(stacked);
        Fingerprint(position.Table.Game).Should().Be(first);

        var table = position.Table;
        var renamed = GameBuilder.BuildCopy(table.Players, table.Services.Stack, table.Services.TurnState,
            table.Services.Cards);
        renamed.State.IsComplete.Should().BeTrue();
        SeatCanonicalForm.Apply(renamed.Game);
        var seats = renamed.State.Players;
        var agents = seats.ToDictionary(p => p, IPlayerAgent (_) => new ScriptedAgent { PlainAnswers = true });
        var driver = renamed.Game.Drive(agents, new GameRandom(7));
        using (driver.Open())
        {
            driver.SetPosition(seats[0], 1, StepStateType.DeclareAttackers);
            await driver.PriorityRoundAsync();
        }

        renamed.Game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(c => Counters(c) == 1).Should().ContainSingle().Which.Name.Should().Be("Fixture Captain");
    }
}
