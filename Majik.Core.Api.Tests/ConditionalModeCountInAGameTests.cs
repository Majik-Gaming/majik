using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>"Choose one. If you control a commander as you cast this spell, you may choose both instead" (CR 601.2b, 700.2,
/// 903.3): the most modes is judged as they are announced, and only then. Fixture spells; no card of the pool has this yet.</summary>
public sealed class ConditionalModeCountInAGameTests
{
    private const string Commander = "Isamaru, Hound of Konda";
    private const int Seed = 348766651;

    private static readonly ModeLimit NoCommanderOne =
        new(new ConditionDef.YouControl(new ObjectFilter.IsCommander()), 1);

    /// <summary>"You gain 3 life." / "Draw a card."</summary>
    private static CardDefinition Rally(string cost = "{0}") => CardDefinition.Sorcery("Fixture Rally", cost)
        .Spell(static t => { }, new EffectDef.Modal(1, 2, Seq.Of(
            new ModeDef("You gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))), NoCommanderOne))
        .Build();

    /// <summary>"Destroy target artifact." / "Destroy target creature."</summary>
    private static CardDefinition Wreck() => CardDefinition.Sorcery("Fixture Wreck", "{0}")
        .Spell(static t => { }, new EffectDef.Modal(1, 2, Seq.Of(
            new ModeDef("Destroy target artifact.", Seq.Of(TargetSpec.Artifact()), new EffectDef.Destroy(new Affected.Target(0))),
            new ModeDef("Destroy target creature.", Seq.Of(TargetSpec.Target("target creature")), new EffectDef.Destroy(new Affected.Target(0)))),
            NoCommanderOne))
        .Build();

    private static TestSeat Seat() => new(Deck: Enumerable.Repeat("Forest", 10).ToArray(), Commanders: [Commander]);

    private static TestGame Game(bool threeSeats = false) =>
        new(Seat(), Seat(), threeSeats ? Seat() : null, format: GameFormat.Commander);

    private static Card InHand(TestGame game, CardDefinition definition, Player? owner = null)
    {
        var player = owner ?? game.Alice;
        return game.Place(player, (Card)DefinitionBuild.Build(definition, player), ZoneType.Hand);
    }

    private static Permanent CommanderOf(TestGame game, Player player) => (Permanent)game.CommandersOf(player)[0];

    private static Permanent ControlCommander(TestGame game, Player? controller = null, Player? owner = null)
    {
        var commander = CommanderOf(game, owner ?? controller ?? game.Alice);
        game.Place(controller ?? game.Alice, commander);
        commander.Controller.Should().BeSameAs(controller ?? game.Alice);
        return commander;
    }

    // CR 903.9a: the owner leaves it in the graveyard.
    private static void LoseCommander(TestGame game, Permanent commander)
    {
        game.Script(game.Alice).QueueYesNo(false);
        game.Leave(commander, ZoneType.Graveyard);
    }

    private static async Task Cast(TestGame game, Card spell, params object[] targets)
    {
        game.SetTurn(game.Alice);
        (await game.CastAsync(game.Alice, spell, targets)).Should().BeTrue();
    }

    // ---- what resolves ----

    [Fact]
    public async Task OwnCommander_MayChooseBoth()
    {
        using var game = Game();
        ControlCommander(game);
        var spell = InHand(game, Rally());
        game.Script(game.Alice).QueueModes(0, 1);
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);

        await Cast(game, spell);
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Alice.Zones.Library.Count).Should().Be((life + 3, library - 1));
    }

    [Fact]
    public async Task CommanderLeavesAfterTheCast_BothModesStillHappen()
    {
        using var game = Game();
        var commander = ControlCommander(game);
        var spell = InHand(game, Rally());
        game.Script(game.Alice).QueueModes(0, 1);
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);

        await Cast(game, spell);
        LoseCommander(game, commander);
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Alice.Zones.Library.Count).Should().Be((life + 3, library - 1));
    }

    [Fact]
    public async Task CommanderArrivesAfterTheCast_OnlyTheChosenModeHappens()
    {
        using var game = Game();
        var spell = InHand(game, Rally());
        game.Script(game.Alice).QueueMode(0);
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);

        await Cast(game, spell);
        ControlCommander(game);
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Alice.Zones.Library.Count).Should().Be((life + 3, library));
    }

    [Fact]
    public async Task CommanderSacrificedToPayForTheSpell_BothModesStayChosen()
    {
        using var game = Game();
        var commander = ControlCommander(game);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var spell = InHand(game, Rally("{1}"));
        game.Script(game.Alice).QueueModes(0, 1);
        game.Script(game.Alice).QueueManaFrom(altar);
        game.Script(game.Alice).QueueYesNo(false);
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);

        await Cast(game, spell);
        commander.Zone.Should().NotBe(ZoneType.Battlefield);
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Alice.Zones.Library.Count).Should().Be((life + 3, library - 1));
    }

    [Fact]
    public async Task OnlyOneModeHasALegalTarget_TheSpellIsCastWithIt()
    {
        using var game = Game();
        ControlCommander(game);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var spell = InHand(game, Wreck());
        game.Script(game.Alice).QueueModes(1);

        await Cast(game, spell, bear);
        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task BothModesChosen_WithIllegalTargets(int gone)
    {
        using var game = Game();
        ControlCommander(game);
        var relic = game.Place(game.Bob, "Ornithopter");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var spell = InHand(game, Wreck());
        game.Script(game.Alice).QueueModes(0, 1);

        await Cast(game, spell, relic, bear);
        game.Leave(relic, ZoneType.Hand);
        if (gone == 2) game.Leave(bear, ZoneType.Hand);
        await game.ResolveAsync();

        // CR 608.2b: one target left, the other mode still happens; none left, the spell does not resolve.
        bear.Zone.Should().Be(gone == 2 ? ZoneType.Hand : ZoneType.Graveyard);
        relic.Zone.Should().Be(ZoneType.Hand);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACopyMadeAfterTheCommanderLeft_HasBothModes()
    {
        using var game = Game();
        var commander = ControlCommander(game);
        var spell = InHand(game, Rally());
        var copier = game.Place(game.Alice, "Reverberate", ZoneType.Hand);
        game.Script(game.Alice).QueueModes(0, 1);
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);

        await Cast(game, spell);
        LoseCommander(game, commander);
        game.AddMana(game.Alice, "RR");
        var original = game.Services.Stack.Top!;
        var copied = await game.CastAsync(game.Alice, copier, original);
        copied.Should().BeTrue(string.Join("; ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Alice.Zones.Library.Count).Should().Be((life + 6, library - 2));
    }

    [Theory]
    [InlineData(ZoneType.Graveyard, true)]
    [InlineData(ZoneType.Graveyard, false)]
    [InlineData(ZoneType.Exile, true)]
    [InlineData(ZoneType.Exile, false)]
    public async Task CastFromAnotherZone_HasTheSameLimit(ZoneType from, bool commander)
    {
        using var game = Game();
        if (commander) ControlCommander(game);
        var spell = InHand(game, Rally("{5}"));
        game.Services.Zones.MoveCard(spell, ZoneType.Hand, from, game.Alice);
        if (commander) game.Script(game.Alice).QueueModes(0, 1);
        else game.Script(game.Alice).QueueMode(0);
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);
        game.SetTurn(game.Alice);
        // From the graveyard it is cast for its cost; from exile, without paying it.
        if (from == ZoneType.Graveyard)
        {
            spell.GrantRuntimeGraveyardCast();
            game.AddMana(game.Alice, "CCCCC");
        }
        else spell.GrantRuntimeExileCast(game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, game.Context().TurnNumber)
            .Single(permitted => permitted.Card == spell).Cost;

        var cast = await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: way));
        cast.Should().BeTrue(string.Join("; ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Alice.Zones.Library.Count).Should().Be((life + 3, library - (commander ? 1 : 0)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOpponentsCard_AsksWhoCastsIt_NotWhoOwnsIt(bool casterHasTheCommander)
    {
        using var game = Game();
        ControlCommander(game, casterHasTheCommander ? game.Alice : game.Bob);
        var spell = InHand(game, Rally(), game.Bob);
        game.Services.Zones.MoveCard(spell, ZoneType.Hand, ZoneType.Exile, game.Bob);
        spell.GrantRuntimeExileCast(game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        if (casterHasTheCommander) game.Script(game.Alice).QueueModes(0, 1);
        else game.Script(game.Alice).QueueMode(0);
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);
        game.SetTurn(game.Alice);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, game.Context().TurnNumber)
            .Single(permitted => permitted.Card == spell).Cost;

        // CR 109.5: "you" is the spell's controller, who casts it.
        var cast = await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: way));
        cast.Should().BeTrue(string.Join("; ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Alice.Zones.Library.Count)
            .Should().Be((life + 3, library - (casterHasTheCommander ? 1 : 0)));
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 2)]
    public async Task ALimitOfTwoOfThreeModes_AllowsTwoWithoutTheCondition(bool commander, int modes)
    {
        using var game = Game();
        if (commander) ControlCommander(game);

        (await CastTrio(game, modes)).Should().Be((8, commander ? 1 : 0));
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseOption))]
    public async Task ALimitOfTwoOfThreeModes_RefusesThreeWithoutTheCondition()
    {
        using var game = Game();

        (await CastTrio(game, 3)).Drawn.Should().Be(0, "three modes is no legal answer (CR 700.2), so the last does not happen");
    }

    /// <summary>"You gain 3 life." / "You gain 5 life." / "Draw a card.": up to three, two without a commander.</summary>
    private static async Task<(int Gained, int Drawn)> CastTrio(TestGame game, int modes)
    {
        var spell = InHand(game, CardDefinition.Sorcery("Fixture Trio", "{0}")
            .Spell(static t => { }, new EffectDef.Modal(1, 3, Seq.Of(
                new ModeDef("You gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
                new ModeDef("You gain 5 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(5))),
                new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))),
                new ModeLimit(new ConditionDef.YouControl(new ObjectFilter.IsCommander()), 2)))
            .Build());
        game.Script(game.Alice).QueueModes(Enumerable.Range(0, modes).ToArray());
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);
        await Cast(game, spell);
        await game.ResolveAsync();
        return (game.Alice.LifeTotal - life, library - game.Alice.Zones.Library.Count);
    }

    // ---- what is offered ----

    public enum Where { Nowhere, CommandZone, Hand, Graveyard, Battlefield, BobsUnderAlice, AlicesUnderBob }

    [Theory]
    [InlineData(Where.CommandZone, 1)]
    [InlineData(Where.Hand, 1)]
    [InlineData(Where.Graveyard, 1)]
    [InlineData(Where.Battlefield, 2)]
    [InlineData(Where.BobsUnderAlice, 2)]
    [InlineData(Where.AlicesUnderBob, 1)]
    public async Task TheMostOfferedFollowsTheCommanderTheCasterControls(Where where, int most)
    {
        var (facade, _, offer) = await CastToModes(where);
        using var disposed = facade;

        (offer.MinModes, offer.MaxModes, offer.ModeOptions!.Count).Should().Be((1, most, 2));
    }

    [Fact]
    public async Task WithoutACommander_AnAnswerOfTwoModesIsRefused()
    {
        var (facade, prompts, offer) = await CastToModes(Where.Nowhere);
        using var disposed = facade;
        offer.MaxModes.Should().Be(1);
        offer.ExpectedKinds.Should().Contain(nameof(ChooseModeCommand)).And.NotContain(nameof(ChoiceCommand));

        var two = async () => await facade.SubmitAsync(new ChoiceCommand("PickN", [Guid.NewGuid(), Guid.NewGuid()])
            { PlayerId = offer.PlayerId });
        await two.Should().ThrowAsync<Exception>();

        var priority = await Answer(facade, prompts, offer, new ChooseModeCommand(1));
        priority.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
    }

    [Fact]
    public async Task TheOnlyCommanderIsAnOpponents_OneMode_AlsoAfterThatOpponentConcedes()
    {
        using var game = Game(threeSeats: true);
        ControlCommander(game, game.Carol);
        var first = InHand(game, Rally());
        var second = InHand(game, Rally());
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);
        game.Script(game.Alice).QueueMode(0);
        await Cast(game, first);
        await game.ResolveAsync();

        using (game.Game.EnterScope()) game.Game.Leave(game.Carol, LeaveReason.Conceded);
        game.Script(game.Alice).QueueMode(0);
        await Cast(game, second);
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Alice.Zones.Library.Count).Should().Be((life + 6, library));
    }

    // ---- forks, saves and bots ----

    [Fact]
    public async Task OnlyOneModeHasALegalTarget_TheOtherCannotBeSelected()
    {
        var (facade, _, offer) = await CastToModes(Where.Battlefield, fixture: Wreck(), bear: true);
        using var disposed = facade;

        offer.MaxModes.Should().Be(2);
        offer.ModeOptions!.Select(mode => mode.IsChoosable).Should().Equal(false, true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AForkOffersAndResolvesTheSameModes(bool commander)
    {
        using var game = Game();
        if (commander) ControlCommander(game);
        var spell = InHand(game, Rally());
        game.SetTurn(game.Alice);
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);
        var expected = (life + 3, library - (commander ? 1 : 0));

        // Before the announcement: the fork asks its own seat the same question.
        var script = new ScriptedAgent { PlainAnswers = true };
        if (commander) script.QueueModes(0, 1);
        else script.QueueMode(0);
        var before = Fork(game, script);
        var player = before.Game.PlayersAsSetUp[0];
        var card = (Card)player.Zones.Hand.GetCards().Single(c => c.InstanceId == spell.InstanceId);
        using (before.UncheckedDriver.Open())
        {
            (await before.UncheckedDriver.ActAsync(player, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
            await before.UncheckedDriver.PriorityRoundAsync();
        }
        (player.LifeTotal, player.Zones.Library.Count).Should().Be(expected);

        // With the spell on the stack: the commander's going does not reach the fork.
        if (commander) game.Script(game.Alice).QueueModes(0, 1);
        else game.Script(game.Alice).QueueMode(0);
        await Cast(game, spell);
        if (commander) LoseCommander(game, CommanderOf(game, game.Alice));
        var after = new ScriptedAgent { PlainAnswers = true };
        if (commander) after.QueueYesNo(false);
        var stacked = Fork(game, after);
        stacked.State.IsComplete.Should().BeTrue();
        using (stacked.UncheckedDriver.Open()) await stacked.UncheckedDriver.PriorityRoundAsync();
        var forked = stacked.Game.PlayersAsSetUp[0];
        (forked.LifeTotal, forked.Zones.Library.Count).Should().Be(expected);
    }

    private static SandboxGame Fork(TestGame game, IPlayerAgent agent) => SandboxGame.From(game.Players,
        new GameRandom(Seed), _ => agent, game.Services.Stack, game.Services.TurnState, game.Services.Cards);

    [Fact]
    public async Task ASaveWithTheSpellOnTheStack_ReplaysToTheSameGame()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var (live, prompts, offer) = await CastToModes(Where.Battlefield, Seed);
        using var disposed = live;
        var priority = await Answer(live, prompts, offer,
            new ChoiceCommand("PickN", offer.ChoiceOptions!.Select(option => option.Id).ToArray()));
        live.LiveStack.Count.Should().Be(1);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayed = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(Where.Battlefield),
            facade => facade.SubscribePrompts(prompt => replayed.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayed);
        while (replayed.Reader.TryRead(out var newer)) restored = newer;
        replay.LiveStack.Count.Should().Be(1);

        (await Resolve(replay, replayed, restored)).Should().Be(await Resolve(live, prompts, priority));

        static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto offer)
        {
            var life = game.Alice.LifeTotal;
            while (!game.LiveStack.IsEmpty)
                offer = await Answer(game, prompts, offer, new PassPriorityCommand());
            game.Alice.LifeTotal.Should().Be(life + 3);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABotCastsItWithinTheMostOffered(bool commander)
    {
        using var game = Game();
        if (commander) ControlCommander(game);
        var spell = InHand(game, Rally());
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false));
        game.SetAgent(game.Alice, bot);
        var (life, library) = (game.Alice.LifeTotal, game.Alice.Zones.Library.Count);
        game.SetTurn(game.Alice);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        var modes = (game.Alice.LifeTotal == life + 3 ? 1 : 0) + (library - game.Alice.Zones.Library.Count);
        modes.Should().BeInRange(1, commander ? 2 : 1);
    }

    // ---- the game through the facade ----

    private static GameFacade Position(Where where, CardDefinition? fixture = null, bool bear = false)
    {
        var facade = LiveTable.CreateCommander(new Seat(Wastes: 20), Commander, new Seat(), Commander).Facade;
        var (alice, bob) = (facade.Alice, facade.Bob);
        using var scope = facade.Game.EnterScope();
        var own = (Card)facade.Game.CommanderCardsOf(alice).Single();
        switch (where)
        {
            case Where.Hand: facade.Game.Place(alice, own, ZoneType.Hand); break;
            case Where.Graveyard: facade.Game.Place(alice, own, ZoneType.Graveyard); break;
            case Where.Battlefield: facade.Game.Place(alice, own, ZoneType.Battlefield); break;
            case Where.AlicesUnderBob: facade.Game.Place(bob, own, ZoneType.Battlefield); break;
            case Where.BobsUnderAlice:
                facade.Game.Place(alice, (Card)facade.Game.CommanderCardsOf(bob).Single(), ZoneType.Battlefield);
                break;
        }
        facade.Game.Place(alice, (Card)DefinitionBuild.Build(fixture ?? Rally(), alice), ZoneType.Hand);
        if (bear) facade.Game.Place(bob, facade.Game.CreateCard(bob, "Grizzly Bears"), ZoneType.Battlefield);
        return facade;
    }

    /// <summary>A started game in which Alice has begun to cast the fixture, stopped at its question about modes.</summary>
    private static async Task<(GameFacade Facade, Channel<PromptDto> Prompts, PromptDto Offer)> CastToModes(
        Where where, int seed = 1, CardDefinition? fixture = null, bool bear = false)
    {
        var facade = Position(where, fixture, bear);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var offer = await Next(prompts);
        while (!(offer.ExpectedKinds.Contains(nameof(CastSpellCommand)) && offer.PlayerId == facade.Alice.Id
                 && facade.CurrentPhase == StateMachine.StepStateType.PreCombatMain))
            offer = await Answer(facade, prompts, offer, SnapshotReplayTests.NextCommand(facade, offer));
        var spell = facade.Alice.Zones.Hand.GetCards().Single(card => card.Name == (fixture?.Name ?? "Fixture Rally"));
        offer = await Answer(facade, prompts, offer,
            new CastSpellCommand(spell.InstanceId, [], XValue: null, ModeIndex: null));
        return (facade, prompts, offer);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
