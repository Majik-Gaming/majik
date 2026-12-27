using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class BorrowCreatureInAGameTests
{
    [Theory]
    [InlineData(2, false, true, false)]
    [InlineData(2, true, true, false)]
    [InlineData(4, false, false, false)]
    [InlineData(4, false, true, true)]
    public async Task ResolvingTheSpellChangesControlBeforeUntappingAndGrantsHaste(int seats, bool own, bool tapped, bool stunned)
    {
        var seat = new TestSeat(Deck: ["Mountain"]);
        using var game = new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
        var holder = own ? game.Alice : game.Bob;
        var creature = (Permanent)game.Place(holder, "Llanowar Elves");
        if (tapped) Fx.Tap(creature, holder);
        Player? untappedUnder = null;
        bool? hasteWhenUntapped = null;
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(e =>
        {
            if (e.Permanent != creature) return;
            untappedUnder = creature.Controller;
            hasteWhenUntapped = creature.HasEffectiveKeyword("Haste");
        });
        if (stunned) creature.Counters.Add(CounterType.Stun);
        var opponent = own ? "" : " an opponent controls";
        var card = Build(game, $"gain control of target creature{opponent} until end of turn. Untap that creature. It gains haste until end of turn");
        game.Script(game.Alice).QueueTargets([creature]);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        creature.Controller.Should().BeSameAs(game.Alice);
        creature.IsTapped.Should().Be(stunned);
        creature.HasEffectiveKeyword("Haste").Should().BeTrue();
        if (tapped && !stunned)
        {
            untappedUnder.Should().BeSameAs(game.Alice);
            hasteWhenUntapped.Should().BeFalse();
        }
        if (!stunned) BlockLegality.CanAttack(creature, out _).Should().BeTrue();
        await game.RunTurnAsync(game.Alice, turn: 2);
        creature.Controller.Should().BeSameAs(holder);
        creature.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStaleOrNowFriendlyTargetDoesNotGetTheRiders(bool blink)
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        await Cast(game, creature);
        if (blink)
        {
            game.Leave(creature, ZoneType.Exile);
            game.Services.Zones.MoveCard(creature, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }
        else game.Services.Effects.Register(ControlEffects.Gain(creature, game.Alice));
        Fx.Tap(creature, creature.Controller);
        await game.ResolveAsync();

        creature.IsTapped.Should().BeTrue();
        creature.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(null)]
    public async Task CleanupLeavesTheUnderlyingControlEffectInBothTheGameAndItsFork(bool? later)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var creature = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        if (later == false) game.Services.Effects.Register(ControlEffects.Gain(creature, game.Carol));
        await Cast(game, creature);
        await game.ResolveAsync();
        creature.Controller.Should().BeSameAs(game.Alice);
        if (later == true) game.Services.Effects.Register(ControlEffects.Gain(creature, game.Carol));

        var fork = SandboxGame.From(game.Players, new GameRandom(7),
            _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var clone = fork.Game.Players.SelectMany(p => p.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Single(p => p.InstanceId == creature.InstanceId);
        clone.HasEffectiveKeyword("Haste").Should().BeTrue();
        fork.Game.Services.Effects.ExpireEndOfTurn();
        var expected = later is null ? game.Bob : game.Carol;
        clone.Controller.Should().BeSameAs(fork.Game.Players.Single(p => p.Id == expected.Id));
        clone.HasEffectiveKeyword("Haste").Should().BeFalse();
        creature.HasEffectiveKeyword("Haste").Should().BeTrue();

        game.Services.Effects.ExpireEndOfTurn();
        creature.Controller.Should().BeSameAs(expected);
        creature.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingTheGameSettlesControlOrRemovesTheOwnedObject(bool ownerLeaves)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var creature = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        await Cast(game, creature);
        await game.ResolveAsync();
        using (game.Game.EnterScope()) game.Game.Leave(ownerLeaves ? game.Bob : game.Alice, LeaveReason.Conceded);
        if (ownerLeaves) creature.Zone.Should().NotBe(ZoneType.Battlefield);
        else creature.Controller.Should().BeSameAs(game.Bob);
    }

    [Fact]
    public async Task ACreatureTakenInCombatStopsAttackingAndKeepsItsAttachments()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        var creature = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var aura = (Permanent)game.Place(game.Bob, "Rancor");
        var equipment = (Permanent)game.Place(game.Bob, "Bonesplitter");
        aura.AttachTo(creature);
        equipment.AttachTo(creature);
        var combat = LiveAttack.Declare(game.Bob, game.Alice, creature);
        combat.IsAttackingOrBlocking(creature).Should().BeTrue();

        await Cast(game, creature);
        await game.ResolveAsync();

        creature.Controller.Should().BeSameAs(game.Alice);
        combat.IsAttackingOrBlocking(creature).Should().BeFalse();
        aura.AttachedTo.Should().BeSameAs(creature);
        equipment.AttachedTo.Should().BeSameAs(creature);
        var mana = EffectiveManaAbilities.For(creature, game.Services.Effects, game.Alice).Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(creature, mana)))
            .Should().BeTrue("haste lets the creature pay its new controller's tap cost");
    }

    [Fact]
    public async Task LosingTheCreatureTypeDoesNotEndEitherEffectEarly()
    {
        using var game = new TestGame();
        var permanent = (Permanent)game.Place(game.Bob, "Ornithopter");
        await Cast(game, permanent);
        await game.ResolveAsync();
        game.Services.Effects.Register(TypeEffects.NotACreature(permanent));

        permanent.IsEffectivelyCreature().Should().BeFalse();
        permanent.Controller.Should().BeSameAs(game.Alice);
        permanent.HasEffectiveKeyword("Haste").Should().BeTrue();
        game.Services.Effects.ExpireEndOfTurn();
        permanent.Controller.Should().BeSameAs(game.Bob);
        permanent.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    public async Task BothBotsBorrowAnOpposingCreatureForAnUpcomingAttack(bool client, bool afterCombat, bool opponent)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, afterCombat ? StepStateType.PostCombatMain : StepStateType.PreCombatMain);
        var target = (Permanent)game.Place(opponent ? game.Bob : game.Alice, "Hill Giant");
        game.Place(game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Act of Treason", ZoneType.Hand);
        for (var land = 0; land < 3; land++) game.Place(game.Alice, "Mountain");
        var bot = client
            ? (IPlayerAgent)new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        using var scope = game.Game.EnterScope();
        var context = game.Context(game.Alice);
        var definition = context.SpellDefinitions!(spell, game.Alice)!;
        CastJudge.HasPayableAim(context, spell, definition).Should().Be(!afterCombat && opponent);
        var action = await bot.ChoosePriorityActionAsync(context);
        if (afterCombat || !opponent) action.Should().NotBeOfType<PriorityAction.CastSpell>();
        else
        {
            action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(spell);
            (await game.ActAsync(game.Alice, action)).Should().BeTrue();
            await game.ResolveAsync();
            target.Controller.Should().BeSameAs(game.Alice);
        }
    }

    // A creature is worth taking for its own attack, or because it can no longer block an attacker the bot has.
    [Theory]
    [InlineData(false, "Wall of Granite", null, null)]
    [InlineData(true, "Wall of Granite", null, null)]
    [InlineData(false, "Ornithopter", null, null)]
    [InlineData(true, "Ornithopter", null, null)]
    [InlineData(false, "Wall of Granite", "Craw Wurm", "Wall of Granite")]
    [InlineData(true, "Wall of Granite", "Craw Wurm", "Wall of Granite")]
    [InlineData(false, "Wall of Granite,Grizzly Bears", null, "Grizzly Bears")]
    [InlineData(true, "Wall of Granite,Grizzly Bears", null, "Grizzly Bears")]
    public async Task BothBotsTakeOnlyACreatureThatAddsToTheirAttack(bool client, string theirs, string? mine, string? taken)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
            var opposing = theirs.Split(',').Select(name => (Permanent)game.Place(game.Bob, name)).ToList();
            if (mine is not null) game.Place(game.Alice, mine);
            var spell = game.Place(game.Alice, "Act of Treason", ZoneType.Hand);
            for (var land = 0; land < 3; land++) game.Place(game.Alice, "Mountain");
            IPlayerAgent bot = client
                ? new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
                : new HeuristicBotAgent();
            game.SetAgent(game.Alice, bot);
            using var scope = game.Game.EnterScope();

            var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

            if (taken is null)
            {
                action.Should().NotBeOfType<PriorityAction.CastSpell>();
                continue;
            }
            action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(spell);
            (await game.ActAsync(game.Alice, action)).Should().BeTrue();
            await game.ResolveAsync();
            opposing.Where(creature => creature.Controller == game.Alice).Select(creature => creature.Name).Should().Equal(taken);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePowerTheSpellGivesCountsForACreatureThatHasNone(bool client)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Ornithopter");
        var spell = game.Place(game.Alice, "Traitorous Instinct", ZoneType.Hand);
        for (var land = 0; land < 4; land++) game.Place(game.Alice, "Mountain");
        IPlayerAgent bot = client
            ? new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        using var scope = game.Game.EnterScope();

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(spell);
    }

    // CR 500.8: another combat is still to come after this second main phase, so the creature can attack in it.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsBorrowAfterCombatOnlyWhenAnotherCombatFollows(bool client, bool another)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        if (another) game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Act of Treason", ZoneType.Hand);
        for (var land = 0; land < 3; land++) game.Place(game.Alice, "Mountain");
        IPlayerAgent bot = client
            ? new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        using var scope = game.Game.EnterScope();

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        (action is PriorityAction.CastSpell cast && cast.Card == spell).Should().Be(another);
    }

    // CR 613.7, 514.2, 800.4a: the later borrower has it until cleanup, or until that player leaves.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASecondBorrowerTakesTheCreatureAndBothEffectsEndInTheSameCleanup(bool secondLeaves)
    {
        var seat = new TestSeat(Deck: ["Mountain", "Mountain"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var creature = (Permanent)game.Place(game.Carol, "Hill Giant");
        game.AddMana(game.Alice, "2R");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Act of Treason", ZoneType.Hand), creature)).Should().BeTrue();
        await game.ResolveAsync();
        game.AddMana(game.Bob, "3RR");
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Act of Aggression", ZoneType.Hand), creature)).Should().BeTrue();
        await game.ResolveAsync();
        creature.Controller.Should().BeSameAs(game.Bob);
        if (secondLeaves)
        {
            using (game.Game.EnterScope()) game.Game.Leave(game.Bob, LeaveReason.Conceded);
            creature.Controller.Should().BeSameAs(game.Alice);
        }

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        creature.Controller.Should().BeSameAs(game.Carol);
        creature.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    // CR 400.7: what comes back is a new object, under its owner, with nothing of the effect on it.
    [Fact]
    public async Task ABorrowedCreatureThatLeavesAndReturnsKeepsNothingOfTheEffect()
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "2RRR");
        game.Script(game.Alice).QueueX(2);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Unwilling Recruit", ZoneType.Hand), creature)).Should().BeTrue();
        await game.ResolveAsync();
        creature.GetEffectivePower().Should().Be(5);

        game.Leave(creature, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(creature, ZoneType.Exile, ZoneType.Battlefield, game.Bob);

        creature.Controller.Should().BeSameAs(game.Bob);
        creature.GetEffectivePower().Should().Be(3);
        creature.HasEffectiveKeyword("Haste").Should().BeFalse();
        BlockLegality.CanAttack(creature, out _).Should().BeFalse();
    }

    // CR 107.4f, 506.4: life pays the Phyrexian red, and the attacker taken from combat can block for its new controller.
    [Theory]
    [InlineData(2, 2)]
    [InlineData(4, 1)]
    [InlineData(2, 0)]
    public async Task ActOfAggressionPaidPartlyWithLifeTakesAnAttackerThatCanThenBlock(int seats, int lifePips)
    {
        using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        var taken = (Permanent)game.Place(game.Bob, "Hill Giant");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Llanowar Elves");
        var combat = LiveAttack.Declare(game.Bob, game.Alice, taken, other);
        Fx.Tap(taken, game.Bob);
        var lands = Enumerable.Range(0, 5 - lifePips).Select(_ => (ICard)game.Place(game.Alice, "Mountain")).ToArray();
        game.Script(game.Alice).QueueManaFrom(lands, Enumerable.Repeat(Majik.Core.ValueObjects.ManaColor.Red, lifePips).ToArray());

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Act of Aggression", ZoneType.Hand), taken)).Should().BeTrue();

        game.Alice.LifeTotal.Should().Be(20 - (2 * lifePips));
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().BeEquivalentTo(new object[] { taken, other });
        await game.ResolveAsync();
        combat.IsAttackingOrBlocking(taken).Should().BeFalse();
        BlockLegality.CanBlock(taken, other, game.Services.Effects).Should().BeTrue();
    }

    [Fact]
    public async Task TheBorrowedTokenKeepsItsOwnerWhenControlReturns()
    {
        using var game = new TestGame();
        var token = Majik.Core.Tokens.TokenFactory.CreateOnBattlefield(new(2, 2), game.Bob, game.Services.Zones);
        await Cast(game, token);
        await game.ResolveAsync();
        token.Controller.Should().BeSameAs(game.Alice);
        token.Owner.Should().BeSameAs(game.Bob);
        token.HasEffectiveKeyword("Haste").Should().BeTrue();

        game.Services.Effects.ExpireEndOfTurn();
        token.Controller.Should().BeSameAs(game.Bob);
        token.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AnOpponentsCommanderKeepsItsIdentityAndAppliesTheLegendRule()
    {
        const string name = "Isamaru, Hound of Konda";
        var seat = new TestSeat(Commanders: [name]);
        using var game = new TestGame(seat, seat, format: GameFormat.Commander);
        var commander = (Permanent)game.CommandersOf(game.Bob).Single();
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(commander, commander.Zone, ZoneType.Battlefield, game.Bob);
        var other = (Permanent)game.Place(game.Alice, name);
        game.Script(game.Bob).QueueYesNo(true);

        await Cast(game, commander);
        await game.ResolveAsync();

        game.Game.Commanders.IsCommander(commander).Should().BeTrue();
        commander.Owner.Should().BeSameAs(game.Bob);
        var onField = new[] { commander, other }.Where(card => card.Zone == ZoneType.Battlefield).Should().ContainSingle().Subject;
        onField.Controller.Should().BeSameAs(game.Alice);
    }

    private static async Task Cast(TestGame game, Permanent creature)
    {
        var card = Build(game, new BorrowCreatureSpellGame().Words);
        game.Script(game.Alice).QueueTargets([creature]);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
    }

    private static ICard Build(TestGame game, string words)
    {
        var family = new InstructionSpellFamily();
        var printed = char.ToUpperInvariant(words[0]) + words[1..] + ".";
        var row = new Majik.Core.CardData.CardEntity { Name = "Borrow Fixture", TypeLine = "Instant", OracleText = printed };
        var reading = family.Read(row, printed);
        reading.Should().NotBeNull();
        var spell = family.DefineSpell(reading!)!;
        var definition = CardDefinition.Instant(row.Name, "{0}");
        definition.Spell(targets => { foreach (var target in spell.Targets) targets.Target(target); }, spell.Effect);
        return game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);
    }
}
