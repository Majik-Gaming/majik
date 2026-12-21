using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscoverInAGameTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcedingDuringDiscoveryClosesOrRefreshesTheOutstandingChoice(bool chooserLeaves)
    {
        var table = Position("Lightning Bolt", 1);
        using var game = table.Facade;
        var flow = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => flow.Writer.TryWrite(p));
        var completed = new List<KeywordActionEvent>();
        var casts = new List<SpellCastEvent>();
        game.EventBus.Subscribe<KeywordActionEvent>(completed.Add);
        game.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell.Card?.Name != Source) casts.Add(e);
        });

        var offer = await StartDiscover(game, flow, "Lightning Bolt", seed: 173);
        var hit = Assert.IsAssignableFrom<Card>(Assert.Single(table.Alice.Zones.Exile.CardsView));
        var exile = hit.Ref;
        var target = await Answer(game, flow, offer, new ChooseYesNoCommand(true));
        Assert.Contains(nameof(ChooseTargetsCommand), target.ExpectedKinds);
        Assert.Contains(target.PlayerCandidates!, candidate => candidate.Id == table.Carol.Id);

        var departing = chooserLeaves ? table.Alice : table.Carol;
        await game.ConcedeAsync(departing.Id).WaitAsync(HangGuard.Bound);
        var next = await NextPrompt(flow);
        Assert.True(departing.HasLost);
        Assert.NotEqual(departing.Id, next.PlayerId);
        if (chooserLeaves)
        {
            Assert.True(hit.HasLeftTheGame);
            Assert.Empty(table.Alice.Zones.Exile.CardsView);
            Assert.Empty(completed);
            Assert.Empty(casts);
        }
        else
        {
            Assert.Contains(nameof(ChooseTargetsCommand), next.ExpectedKinds);
            Assert.DoesNotContain(next.PlayerCandidates!, candidate => candidate.Id == departing.Id);
            Assert.Equal(exile, hit.Ref);
            next = await Answer(game, flow, next, new ChooseTargetsCommand([table.Bob.Id]));
            Assert.Same(hit, Assert.Single(casts).Spell.Card);
            Assert.Equal(exile with { Incarnation = exile.Incarnation + 1 }, hit.Ref);
            Assert.Same(hit, Assert.Single(Assert.Single(completed).Objects));
        }
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.Null(game.LiveStack.CurrentlyResolving);
    }

    [Theory]
    [InlineData("way")]
    [InlineData("targets")]
    [InlineData("mana")]
    public async Task ANewExileIncarnationCannotUseTheOpenCastChoice(string step)
    {
        var name = step == "targets" ? "Lightning Bolt" : Mouse;
        var table = Position(name, 2, ["Mountain", "Mountain"]);
        using var game = table.Facade;
        var flow = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => flow.Writer.TryWrite(p));
        var casts = new List<SpellCastEvent>();
        game.EventBus.Subscribe<SpellCastEvent>(casts.Add);

        var offer = await StartDiscover(game, flow, name, seed: 173);
        var hit = Assert.IsAssignableFrom<Card>(Assert.Single(table.Alice.Zones.Exile.CardsView));
        var offered = hit.Ref;
        var prompt = await Answer(game, flow, offer, new ChooseYesNoCommand(true));
        var target = new ChooseTargetsCommand([table.Bob.Id]);
        if (step == "mana")
        {
            var offspring = Assert.Single(prompt.ModeOptions!, way =>
                way.Text.Contains("offspring", StringComparison.OrdinalIgnoreCase));
            prompt = await Answer(game, flow, prompt, new ChooseModeCommand(offspring.Index));
            Assert.Contains(nameof(ChooseManaCommand), prompt.ExpectedKinds);
        }
        GameCommand answer = step switch
        {
            "mana" => new ChooseManaCommand([]),
            "targets" => target,
            _ => new ChooseModeCommand(prompt.ModeOptions![0].Index),
        };

        game.Zones.MoveCardTo(hit, ZoneType.Graveyard);
        game.Zones.MoveCardTo(hit, ZoneType.Exile);
        var priority = await Answer(game, flow, prompt, answer);

        Assert.Contains(nameof(PassPriorityCommand), priority.ExpectedKinds);
        Assert.Equal(offered with { Incarnation = offered.Incarnation + 2 }, hit.Ref);
        Assert.Same(hit, Assert.Single(table.Alice.Zones.Exile.CardsView));
        Assert.Equal(Source, Assert.Single(casts).Spell.Card!.Name);
        Assert.All(table.Alice.Zones.Battlefield.CardsView.OfType<Land>(), land => Assert.False(land.IsTapped));
        Assert.Null(game.LiveStack.CurrentlyResolving);
        Assert.Empty(game.LiveStack.GetAll());
    }

    [Fact]
    public async Task ARefusedDiscoverPaymentDoesNotCarryOffspringToTheNextCast()
    {
        var table = Position(Mouse, 2, ["Mountain", "Mountain"]);
        using var game = table.Facade;
        var flow = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => flow.Writer.TryWrite(p));
        var casts = new List<SpellCastEvent>();
        game.EventBus.Subscribe<SpellCastEvent>(casts.Add);

        var prompt = await StartDiscover(game, flow, Mouse, seed: 173);
        var hit = Assert.IsAssignableFrom<Card>(Assert.Single(table.Alice.Zones.Exile.CardsView));
        prompt = await Answer(game, flow, prompt, new ChooseYesNoCommand(true));
        var offspring = Assert.Single(prompt.ModeOptions!, way => way.Text.Contains("offspring", StringComparison.OrdinalIgnoreCase));
        prompt = await Answer(game, flow, prompt, new ChooseModeCommand(offspring.Index));
        Assert.Contains(nameof(ChooseManaCommand), prompt.ExpectedKinds);

        game.Zones.MoveCardTo(hit, ZoneType.Graveyard);
        game.Zones.MoveCardTo(hit, ZoneType.Exile);
        var returned = hit.Ref;
        hit.GrantRuntimeExileCast(table.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        prompt = await Answer(game, flow, prompt, new ChooseManaCommand([]));

        Assert.Contains(nameof(PassPriorityCommand), prompt.ExpectedKinds);
        Assert.Equal(returned, hit.Ref);
        Assert.Same(hit, Assert.Single(table.Alice.Zones.Exile.CardsView));
        Assert.Equal(Source, Assert.Single(casts).Spell.Card!.Name);
        var paidInExile = hit.WasOffspringPaid;
        var coloursInExile = hit.PendingCastColorCounts;

        prompt = await Answer(game, flow, prompt, new CastSpellCommand(hit.InstanceId, [], null, null, "exile"));
        if (prompt.ModeOptions is { } ways)
        {
            var plain = Assert.Single(ways, way => !way.Text.Contains("offspring", StringComparison.OrdinalIgnoreCase));
            prompt = await Answer(game, flow, prompt, new ChooseModeCommand(plain.Index));
        }
        Assert.Equal(2, casts.Count);
        Assert.Same(hit, casts[1].Spell.Card);
        Assert.Equal(0, Assert.IsType<Majik.Core.Spells.Spell>(casts[1].Spell).ManaSpent.Total);

        for (var i = 0; i <= 2 * game.Seats.Count && game.LiveStack.GetAll().Any(); i++)
        {
            Assert.Contains(nameof(PassPriorityCommand), prompt.ExpectedKinds);
            prompt = await Answer(game, flow, prompt, new PassPriorityCommand());
        }

        Assert.Empty(game.LiveStack.GetAll());
        Assert.Equal(ZoneType.Battlefield, hit.Zone);
        Assert.DoesNotContain(table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.False(paidInExile);
        Assert.Null(coloursInExile);
        Assert.All(table.Alice.Zones.Battlefield.CardsView.OfType<Land>(), land => Assert.False(land.IsTapped));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWaitingOrStackedDiscoveryForksBeforeTheExileAndOutlivesItsSource(bool waiting)
    {
        using var game = new TestGame(new(Deck: ["Plains", "Grizzly Bears", "Forest"]), carol: new());
        var hit = Assert.IsAssignableFrom<Card>(game.Alice.Zones.Library.CardsView[1]);
        var source = await game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(Fixture(2), game.Alice));
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        if (!waiting)
        {
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context());
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        }
        var fork = SandboxGame.From(game.Players, new GameRandom(188), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(false);
            return script;
        }, game.Services.Stack, game.Services.TurnState, game.Services.Cards!);
        Assert.True(fork.State.IsComplete);
        var copiedHit = fork.State.CardMap[hit.InstanceId];
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Hand, copiedHit.Zone);
        Assert.Equal(ZoneType.Library, hit.Zone);

        game.Services.Zones.MoveCardTo(source, ZoneType.Graveyard);
        game.Script(game.Alice).QueueYesNo(true);
        var casts = game.Record<SpellCastEvent>();
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Battlefield, hit.Zone);
        Assert.Same(hit, Assert.Single(casts).Spell.Card);
        Assert.Equal(ZoneType.Hand, copiedHit.Zone);
        Assert.Equal(new[] { "Forest", "Plains" }, game.Alice.Zones.Library.CardsView.Select(c => c.Name));
    }

    [Fact]
    public async Task ASpellCopyDiscoversForItsOwnControllerBeforeTheOriginal()
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears"]), carol: new(Deck: ["Hill Giant"]));
        var discover = new EffectDef.Discover(new QuantityDef.Fixed(4));
        var definition = CardDefinition.Sorcery(Source, "{0}").WithSpell(new SpellDef(default, discover)).Build();
        var source = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var aliceHit = Assert.Single(game.Alice.Zones.Library.CardsView);
        var carolHit = Assert.Single(game.Carol.Zones.Library.CardsView);
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Carol).QueueYesNo(false);

        Assert.True(await game.CastAsync(game.Alice, source));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Carol);
        await game.ResolveAsync();

        Assert.Equal(new[] { game.Carol, game.Alice }, completed.Select(e => e.Player));
        Assert.Equal(new[] { carolHit, aliceHit }, completed.Select(e => Assert.Single(e.Objects)));
        Assert.Equal(ZoneType.Battlefield, aliceHit.Zone);
        Assert.Equal(ZoneType.Hand, carolHit.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADiscoveredCommanderUsesTheHandReplacementAfterTheCastIsDeclined(bool useCommandZone)
    {
        using var game = new TestGame(new(Commanders: ["Isamaru, Hound of Konda"]),
            new(Commanders: ["Ragavan, Nimble Pilferer"]), new(Commanders: ["Ayula, Queen Among Bears"]),
            format: GameFormat.Commander);
        var commander = Assert.Single(game.CommandersOf(game.Alice));
        game.Place(game.Alice, commander, ZoneType.Library);
        game.Place(game.Alice, "Plains", ZoneType.Library);
        game.Alice.Zones.Library.RemoveCard(commander);
        game.Alice.Zones.Library.InsertCardAt(0, commander);
        var original = commander.Ref;
        var moves = game.Record<CardMovedEvent>();
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(useCommandZone);
        await game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(Fixture(2), game.Alice));

        await game.ResolveAsync();

        var destination = useCommandZone ? ZoneType.Command : ZoneType.Hand;
        Assert.Equal(destination, commander.Zone);
        Assert.Equal(original with { Incarnation = original.Incarnation + 2 }, commander.Ref);
        moves.Where(e => e.Card == commander).Select(e => (e.FromZone, e.ToZone))
            .Should().Equal((ZoneType.Library, ZoneType.Exile), (ZoneType.Exile, destination));
        Assert.Same(commander, Assert.Single(Assert.Single(completed).Objects));
        Assert.Empty(game.Script(game.Bob).YesNoAsked);
        Assert.Empty(game.Script(game.Carol).YesNoAsked);
        Assert.Equal(0, game.Game.Commanders.CastsFromCommandZone(commander.InstanceId, game.Alice.Id));
    }
}
