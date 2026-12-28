using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BecomesTappedInAGameTests
{
    private const string Sulu = "Lieutenant Hikaru Sulu";

    [Fact]
    public async Task TheTapAndExploreRowsPlayWithTheirExistingPartners()
    {
        var product = new TriggerProductInAGameTests();
        // Theory rows are discovered at execution time. Select by row ID so this check can run by itself.
        var count = 0;
        foreach (var row in TriggerProductInAGameTests.Pairs())
        {
            if (row is not [string at, string head, string then, string words] || at != "becomes-tapped" && then != "explore") continue;
            product.ThePairIsInTheProductAndClaimed(at, head, then, words);
            await product.EachEventMakesTheInstructionHappenOnce(at, head, then, words);
            await product.TheControllerOfAStolenSourceGetsTheInstruction(at, head, then, words);
            if (words.StartsWith(TriggerProductGame.May, StringComparison.Ordinal))
                await product.ADeclineDoesWhatTheInstructionSays(at, head, then, words);
            count++;
        }

        Assert.True(count > 1);
    }

    [Fact]
    public async Task ARealTapExploresOnce()
    {
        var frame = TriggerProductGame.Frame(BecomesTappedEventGame.Self, "it explores");
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Scout", "", 1, 4).WithAbility(frame).Build(), game.Alice));
        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Tap(source, game.Bob));
            Assert.False(Fx.Tap(source, game.Bob));
        }

        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SuluExploresOnAnAttackACrewCostAndAnOpponentsSpell(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players.Last(seat => seat != you);
        var sulu = (Permanent)game.Place(you, Sulu);
        var crewed = (Permanent)game.Place(you, "Sleek Schooner");
        var blocker = (Permanent)game.Place(foe, "Grizzly Bears");
        var explored = game.Record<CreatureExploredEvent>();
        var explorer = sulu.Ref;
        sulu.ClearSummoningSickness();
        game.AddMana(you, "{2}{U}");
        var evade = Assert.Single(sulu.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(you, evade, sulu));
        await game.ResolveAsync();
        Assert.True(game.Services.Effects.HasRestriction(sulu, CombatRestriction.CannotBeBlocked));
        Assert.False(game.Services.Effects.HasRestriction(blocker, CombatRestriction.CannotBeBlocked));

        var lands = Enumerable.Range(0, 4).Select(_ => game.Place(you, "Forest", ZoneType.Library)).ToArray();
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(sulu, foe)]));
        await game.RunTurnAsync(you);
        Assert.Single(explored);
        Assert.True(sulu.IsTapped);

        sulu.Untap();
        game.SetTurn(you);
        var crew = Assert.Single(crewed.Abilities.OfType<ActivatedAbility>());
        var announcements = game.Record<StackObjectAddedEvent>();
        game.Script(you).QueueChoice(_ => [sulu]);
        Assert.True(await game.ActivateAsync(you, crew));
        Assert.False(crewed.IsEffectivelyCreature());
        Assert.Single(explored);
        await game.ResolveAsync();
        Assert.Equal(2, explored.Count);
        Assert.True(crewed.IsEffectivelyCreature());
        Assert.Collection(announcements,
            e => Assert.Same(crewed, Assert.IsAssignableFrom<ActivatedAbility>(e.StackObject).Source),
            e => Assert.Same(sulu, Assert.IsAssignableFrom<TriggeredAbility>(e.StackObject).Source));

        sulu.Untap();
        game.SetTurn(foe);
        var tap = game.Place(foe, (Card)DefinitionBuild.Build(CardDefinition.Instant("Fixture Tap", "{U}")
            .Spell(targets => targets.Target(Targeting.TargetSpec.CreaturePermanent), new EffectDef.Tap(new Affected.Target(0)))
            .Build(), foe), ZoneType.Hand);
        game.AddMana(foe, "{U}");
        Assert.True(await game.CastAsync(foe, tap, sulu));
        await game.ResolveAsync();

        Assert.Equal(3, explored.Count);
        Assert.All(explored, e =>
        {
            Assert.Equal(explorer, e.ExploredObject);
            Assert.Same(you, e.Controller);
            Assert.True(e.RevealedLand);
            Assert.Contains(e.RevealedCard, lands);
            Assert.Equal(ZoneType.Hand, e.RevealedCard!.Zone);
        });
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task ADepartedExplorerStillExploresForItsLastController(int seats, bool land)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, Sulu);
        var explorer = source.Ref;
        source.ChangeController(game.Bob);
        var top = game.Place(game.Bob, land ? "Forest" : "Grizzly Bears", ZoneType.Library);
        var explored = game.Record<CreatureExploredEvent>();
        game.Script(game.Bob).QueueExploreKeepOnTop(false);

        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Tap(source, game.Alice));
            game.Leave(source, ZoneType.Exile);
            await game.Services.Zones.MoveCardAsync(source, ZoneType.Exile, ZoneType.Battlefield,
                ResolutionContext.For(game.Alice, null, null, chosenTargets: null));
        }
        await game.ResolveAsync();

        var action = Assert.Single(explored);
        Assert.Equal(explorer, action.ExploredObject);
        Assert.Same(game.Bob, action.Controller);
        Assert.Same(top, action.RevealedCard);
        Assert.Equal(land ? ZoneType.Hand : ZoneType.Graveyard, top.Zone);
        Assert.NotEqual(explorer, source.Ref);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData("Whenever a creature you control becomes tapped")]
    [InlineData("Whenever equipped creature becomes tapped")]
    [InlineData("When enchanted land becomes tapped")]
    public async Task AWatchedTapNamesOnlyTheMatchingObject(string head)
    {
        using var game = Seats(4);
        var you = game.Alice;
        var frame = TriggerProductGame.Frame(head, "it explores");
        var land = head.Contains("land", StringComparison.Ordinal);
        var host = (Permanent)game.Place(you, land ? "Forest" : "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, land ? "Forest" : "Grizzly Bears");
        var builder = head.Contains("enchanted", StringComparison.Ordinal)
            ? CardDefinition.Enchantment("Fixture Attachment", "").WithSubtype(CardSubtype.Aura)
            : CardDefinition.Artifact("Fixture Attachment", "").WithSubtype(CardSubtype.Equipment);
        var source = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(builder.WithAbility(frame).Build(), you));
        if (head.Contains("chant", StringComparison.Ordinal) || head.Contains("equipped", StringComparison.Ordinal))
            source.AttachTo(host);
        using (game.Game.EnterScope())
        {
            Fx.Tap(source, you);
            Fx.Tap(other, game.Bob);
            Fx.Tap(host, game.Bob);
        }

        var actions = game.Record<CreatureExploredEvent>();
        await game.ResolveAsync();
        Assert.Same(host, Assert.Single(actions).Creature);
        Assert.Equal(1, host.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData("Whenever this creature becomes tapped for mana")]
    [InlineData("Whenever this creature is tapped for mana")]
    [InlineData("Whenever this creature becomes tapped during your turn")]
    public void AnUnprovedHeadStaysUnread(string head) => Assert.Null(TriggerProductGame.TryFrame(head, "it explores"));

    [Fact]
    public async Task ArrivalAndPhasingDoNotTapAndVigilanceDoesNotTrigger()
    {
        using var game = new TestGame();
        var frame = TriggerProductGame.Frame(BecomesTappedEventGame.Self, "it explores");
        var source = (Permanent)game.Enter(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Scout", "", 1, 4).WithKeyword("Vigilance")
                .WithAbility(new EntersTappedDef()).WithAbility(frame).Build(), game.Alice));
        Assert.True(source.IsTapped);
        source.SetPhasedStatus(new(game.Alice.Id));
        Assert.False(Fx.Untap(source));
        source.SetPhasedStatus(null);
        Assert.True(source.IsTapped);

        Assert.True(Fx.Untap(source));
        source.SetPhasedStatus(new(game.Alice.Id));
        Assert.False(Fx.Tap(source, game.Bob));
        source.SetPhasedStatus(null);
        Assert.False(source.IsTapped);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        var explored = game.Record<CreatureExploredEvent>();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        source.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        Assert.False(source.IsTapped);
        Assert.Empty(explored);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsAnswerThePublicExploreChoice(bool desktopBot)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Sulu);
        var top = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var action = game.Record<CreatureExploredEvent>();
        IPlayerAgent agent = desktopBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, agent);
        using (game.Game.EnterScope()) Fx.Tap(source, game.Bob);
        await game.ResolveAsync();

        Assert.Same(top, Assert.Single(action).RevealedCard);
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Same(top, game.Alice.Zones.Library.CardsView[0]);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    [Fact]
    public async Task SuluCanExploreAfterHeStopsBeingACreature()
    {
        using var game = Seats(4);
        var source = (Permanent)game.Place(game.Alice, Sulu);
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Artifact));
            game.Services.Effects.Register(TypeEffects.NotACreature(source));
            Assert.False(source.IsEffectivelyCreature());
            Fx.Tap(source, game.Bob);
        }

        var explored = game.Record<CreatureExploredEvent>();
        await game.ResolveAsync();
        Assert.Same(source, Assert.Single(explored).Creature);
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task TheFiringIsRemovedWhenItsControllerConcedes()
    {
        using var game = Seats(4);
        var source = (Permanent)game.Place(game.Bob, Sulu);
        var land = game.Place(game.Bob, "Forest", ZoneType.Library);
        var explored = game.Record<CreatureExploredEvent>();
        using (game.Game.EnterScope()) Fx.Tap(source, game.Alice);
        Assert.Equal(1, game.Services.Triggers.PendingCount);

        var left = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await left;

        Assert.Empty(explored);
        Assert.NotEqual(ZoneType.Hand, land.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OnlyTheMatchingTapsFireOnABoardOfAnySize(int otherPermanents)
    {
        using var game = Seats(4);
        var frame = TriggerProductGame.Frame("Whenever a creature you control becomes tapped", "it explores");
        game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Enchantment("Fixture Watcher", "").WithAbility(frame).Build(), game.Alice));
        var matching = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var others = Enumerable.Range(0, otherPermanents)
            .Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        var explored = game.Record<CreatureExploredEvent>();
        using (game.Game.EnterScope())
        {
            foreach (var other in others) Fx.Tap(other, game.Alice);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            Fx.Tap(matching, game.Bob);
        }
        await game.ResolveAsync();
        Assert.Same(matching, Assert.Single(explored).Creature);
    }

    private static TestGame Seats(int seats) => seats == 2 ? new() : new(carol: new(), dave: new());
}
