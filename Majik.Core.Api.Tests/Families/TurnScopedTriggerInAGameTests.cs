using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TurnScopedTriggerInAGameTests
{
    [Theory]
    [InlineData("Until end of turn, whenever you cast a creature spell, draw a card", true)]
    [InlineData("Whenever you cast a creature spell this turn, draw a card", false)]
    public void BothPrintedDurationsRoundTrip(string text, bool leading)
    {
        var grammar = Grammar.Engine.Start();
        var read = grammar.Read<EffectDef.RepeatThisTurn>(NodeKind.Effect, new Phrase(text));
        Assert.NotNull(read);
        Assert.Equal(leading, read.UntilEndOfTurn);
        Assert.Equal(SliceInfo.Lower(text), grammar.Render(NodeKind.Effect, read));
        Assert.Null(grammar.Read<EffectDef.RepeatThisTurn>(NodeKind.Effect,
            new Phrase("Whenever you cast a creature spell next turn, draw a card")));
    }

    [Theory]
    [InlineData("heuristic", false)]
    [InlineData("heuristic", true)]
    [InlineData("mcts", false)]
    [InlineData("mcts", true)]
    public async Task BotsLookForAnAffordableFutureCast(string strategy, bool hasFollowUp)
    {
        using var game = Table(2);
        var you = game.Alice;
        var setup = game.Place(you, "Glimpse of Nature", ZoneType.Hand);
        if (hasFollowUp)
            game.Place(you, "Grizzly Bears", ZoneType.Hand);
        else
            game.Place(you, "Grizzly Bears");
        for (var land = 0; land < 3; land++) game.Place(you, "Forest");
        game.SetAgent(you, Majik.Bot.BotSeat.Create(you, "Burn", 1, strategy));
        var cast = game.Record<SpellCastEvent>();
        await game.ResolveAsync();
        if (hasFollowUp)
            Assert.Equal(new[] { "Glimpse of Nature", "Grizzly Bears" }, cast.Select(e => e.Spell.Card.Name));
        else
        {
            Assert.Empty(cast);
            Assert.Equal(ZoneType.Hand, setup.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task TwoResolutionsEachDrawForEveryLaterCreatureCast(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var row = EmbeddedCardRepository.Shared.GetByName("Glimpse of Nature")!;
        var family = new InstructionSpellFamily();
        var reading = family.Read(row, Assert.Single(PrintedLines.Of(row), line => line.Number > 0));
        Assert.NotNull(reading);
        Assert.NotNull(family.DefineSpell(reading));

        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        await ScenarioKit.CastAndCopy(game, you, you, row.Name, "G");
        var source = Assert.Single(you.Zones.Graveyard.GetCards(), card => card.Name == row.Name);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Exile);
        var library = you.Zones.Library.Count;
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        await ScenarioKit.Cast(game, game.Bob, "Spectral Sailor", "U");
        await game.ResolveAsync();
        Assert.Equal(library, you.Zones.Library.Count);

        for (var cast = 1; cast <= 2; cast++)
        {
            await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
            await game.ResolveAsync();
            Assert.Equal(library - 2 * cast, you.Zones.Library.Count);
        }
        Assert.Equal(4, fired.Count);
        Assert.All(fired, match => Assert.Same(source, match.Ability.Source));

        await game.RunTurnAsync(you, turn: 1);
        game.SetTurn(you, turn: 2);
        library = you.Zones.Library.Count;
        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        Assert.Equal(library, you.Zones.Library.Count);
    }

    [Fact]
    public async Task ForkBothBeforeTheEventAndAfterAStackCopyAndCounter()
    {
        using var game = Table(4);
        var you = game.Alice;
        game.Place(you, "Forest");
        game.Place(you, "Forest");
        var bears = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var library = you.Zones.Library.Count;
        await ScenarioKit.CastAndCopy(game, you, you, "Glimpse of Nature", "G");
        var before = Fork(game);
        var forkYou = before.Game.Players[0];
        using (before.Driver.Open())
        {
            Assert.True(await before.Driver.ActAsync(forkYou,
                new PriorityAction.CastSpell(before.State.CardMap[bears.InstanceId], [])));
            await before.Driver.PriorityRoundAsync();
        }
        Assert.Equal(library - 2, forkYou.Zones.Library.Count);
        Assert.Equal(library, you.Zones.Library.Count);
        Assert.Equal(ZoneType.Hand, bears.Zone);

        Assert.True(await game.CastAsync(you, bears));
        await CounterAbilityGame.PutPending(game, you);
        var stack = game.Services.Stack;
        var originals = stack.TargetableEntries().OfType<StackEntry>()
            .Where(entry => entry.Object is RepeatingDelayedTriggeredAbility).ToArray();
        Assert.Equal(2, originals.Length);
        var bobLibrary = game.Bob.Zones.Library.Count;
        using (game.Game.EnterScope())
            OntoTheStack.CopyTriggeredMode(stack, originals[0], game.Bob, game.Services.EventBus);
        await ScenarioKit.Cast(game, game.Bob, "Disallow", "1UU", originals[0]);

        var onStack = Fork(game);
        using (onStack.Driver.Open()) await onStack.Driver.PriorityRoundAsync();
        Assert.Equal(library - 1, onStack.Game.Players[0].Zones.Library.Count);
        Assert.Equal(bobLibrary - 1, onStack.Game.Players[1].Zones.Library.Count);
        Assert.Equal(library, you.Zones.Library.Count);

        await game.ResolveAsync();
        Assert.Equal(library - 1, you.Zones.Library.Count);
        Assert.Equal(bobLibrary - 1, game.Bob.Zones.Library.Count);
        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        Assert.Equal(library - 3, you.Zones.Library.Count);
    }

    [Fact]
    public async Task LeavingRemovesARegistrationAndItsAlreadyStackedFiring()
    {
        using var game = Table(4);
        await ScenarioKit.CastAndCopy(game, game.Alice, game.Bob, "Glimpse of Nature", "G");
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Grizzly Bears", "1G");
        await CounterAbilityGame.PutPending(game, game.Bob);
        Assert.IsType<RepeatingDelayedTriggeredAbility>(game.Services.Stack.Top);
        var concession = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);
        Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed, trigger => trigger.Controller == game.Bob);
        Assert.Empty(game.Services.Stack.GetAll());

        game.SetTurn(game.Alice);
        var library = game.Alice.Zones.Library.Count;
        await ScenarioKit.Cast(game, game.Alice, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        Assert.Equal(library - 1, game.Alice.Zones.Library.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ARegistrationFromAnActivationKeepsItsControllerSourceAndX(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var owner = game.Bob;
        var watch = new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature));
        var activation = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{X}")),
            default, new EffectDef.RepeatThisTurn(new TriggeredAbilityDef(watch, new EffectDef.Draw(QuantityDef.AnnouncedX))),
            TimingDef.AnyTime);
        var definition = CardDefinition.Creature("Fixture source", "", 1, 1).WithAbility(activation).Build();
        var source = game.Place(owner, (Permanent)DefinitionBuild.Build(definition, owner));
        using (game.Game.EnterScope()) source.ChangeController(you);
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        var sourceObject = source.Ref;
        game.AddMana(you, "CC");
        game.Script(you).QueueX(2);
        Assert.True(await game.ActivateAsync(you, ability));
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        await game.ResolveAsync();

        var library = you.Zones.Library.Count;
        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await CounterAbilityGame.PutPending(game, you);
        var firing = Assert.IsType<RepeatingDelayedTriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(you, firing.Controller);
        Assert.Equal(sourceObject, firing.SourceObject);
        await game.ResolveAsync();
        Assert.Equal(library - 2, you.Zones.Library.Count);
    }

    private static SandboxGame Fork(TestGame game)
    {
        var fork = SandboxGame.From(game.Players, new GameRandom(104),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack,
            game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        return fork;
    }

    [Fact]
    public async Task OneHundredRegistrationsEachFireAgainForTheNextMatch()
    {
        using var game = Table(4);
        var you = game.Alice;
        var watch = new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature));
        var frame = new TriggeredAbilityDef(watch, new EffectDef.GainLife(QuantityDef.Of(1)));
        var definition = CardDefinition.Instant("Fixture cast watcher", "{0}")
            .Spell(_ => { }, new EffectDef.RepeatThisTurn(frame)).Build();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        for (var count = 0; count < 100; count++)
        {
            var card = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
            Assert.True(await game.CastAsync(you, card));
        }
        await game.ResolveAsync();
        Assert.Empty(firings);
        var life = you.LifeTotal;

        for (var cast = 1; cast <= 2; cast++)
        {
            await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
            await game.ResolveAsync();
            Assert.Equal(life + cast * 100, you.LifeTotal);
        }
        Assert.Equal(200, firings.Select(match => match.Ability.Id).Distinct().Count());
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        game.SetTurn(game.Alice);
        return game;
    }
}
