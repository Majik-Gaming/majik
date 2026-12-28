using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SourceBoundExileInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ExileEndsWhenItsSourceLeaves(int seats)
    {
        string[] mana = ["Plains", "Plains", "Plains", "Plains", "Plains"];
        var caster = new Seat(Hand: ["Malfunctioning Holodeck", "Disenchant"], Battlefield: mana);
        var opponent = new Seat(Battlefield: ["Grizzly Bears"]);
        var table = seats == 2 ? LiveTable.Create(caster, opponent)
            : LiveTable.Create(caster, opponent, new Seat(), new Seat());
        var source = table.In(table.Alice, ZoneType.Hand, "Malfunctioning Holodeck");
        var removal = table.In(table.Alice, ZoneType.Hand, "Disenchant");
        var victim = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var cast = false;
        var removed = false;
        table.PreferTargets.Add(victim.InstanceId);

        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || table.StackCount > 0) return null;
            if (!cast)
            {
                cast = true;
                return LiveTable.Cast(source);
            }
            if (removed || victim.Zone != ZoneType.Exile) return null;
            removed = true;
            table.PreferTargets.Clear();
            table.PreferTargets.Add(source.InstanceId);
            return LiveTable.Cast(removal);
        });

        table.Problems.Should().BeEmpty();
        removed.Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Graveyard);
        table.Bob.Zones.Battlefield.GetCards().Should().Contain(victim);
    }

    [Fact]
    public async Task TheOlderFiringCannotExileAfterAFlicker()
    {
        using var game = new TestGame();
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Craw Wurm");
        var seen = new List<ICard>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Exile && move.Card.Owner == game.Bob) seen.Add(move.Card);
        });
        var source = game.Enter(game.Alice, "Banisher Priest");
        game.Leave(source, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, source);
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueTargets([second]);

        await game.ResolveAsync();

        Assert.Single(seen);
        Assert.Equal(ZoneType.Exile, seen[0].Zone);
        game.Leave(source, ZoneType.Hand);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
    }

    [Fact]
    public async Task PhasingKeepsTheHoldAndReturnUsesANewObjectUnderItsOwner()
    {
        using var game = new TestGame();
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var original = victim.Ref;
        victim.Counters.Add(CounterType.PlusOnePlusOne, 1);
        game.Script(game.Alice).QueueTargets([victim]);
        var source = (Permanent)game.Enter(game.Alice, "Malfunctioning Holodeck");

        PhaseGroups.Apply([source], []);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, victim.Zone);
        PhaseGroups.Apply([], [source]);
        source.ChangeController(game.Bob);
        Assert.Equal(ZoneType.Exile, victim.Zone);

        game.Leave(source, ZoneType.Hand);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
        Assert.Same(game.Bob, victim.Controller);
        Assert.NotEqual(original, victim.Ref);
        Assert.Equal(0, victim.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task AGroupLeavesAndReturnsInOneEvent(int count)
    {
        using var game = new TestGame();
        var victims = Enumerable.Range(0, count).Select(_ => game.Place(game.Bob, "Grizzly Bears")).ToList();
        var exileBatches = new List<SimultaneousMoves?>();
        var returnBatches = new List<SimultaneousMoves?>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card.Owner != game.Bob) return;
            if (move.ToZone == ZoneType.Exile) exileBatches.Add(move.Simultaneous);
            if (move.FromZone == ZoneType.Exile) returnBatches.Add(move.Simultaneous);
        });

        var source = game.Enter(game.Alice, "Temporary Lockdown");
        await game.ResolveAsync();
        Assert.All(victims, card => Assert.Equal(ZoneType.Exile, card.Zone));
        game.Leave(source, ZoneType.Graveyard);

        Assert.All(victims, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        Assert.Equal(count, exileBatches.Count);
        Assert.Equal(count, returnBatches.Count);
        if (count > 1)
        {
            Assert.NotNull(exileBatches[0]);
            Assert.NotNull(returnBatches[0]);
            Assert.All(exileBatches, batch => Assert.Same(exileBatches[0], batch));
            Assert.All(returnBatches, batch => Assert.Same(returnBatches[0], batch));
        }
    }

    [Fact]
    public async Task TenDepartingSourcesReleaseOneBatch()
    {
        using var game = new TestGame();
        var sources = new List<ICard>();
        var victims = new List<ICard>();
        for (var i = 0; i < 10; i++)
        {
            var victim = game.Place(game.Bob, "Grizzly Bears");
            game.Script(game.Alice).QueueTargets([victim]);
            victims.Add(victim);
            sources.Add(game.Enter(game.Alice, "Banisher Priest"));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Exile, victim.Zone);
        }
        var batches = new List<SimultaneousMoves?>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Exile) batches.Add(move.Simultaneous);
        });

        var resolution = ResolutionContext.For(game.Alice, null, null, chosenTargets: null);
        await game.Services.Zones.MoveCardsToAsync(sources.Select(card => new ZoneMove(card, ZoneType.Graveyard)).ToList(), resolution);

        Assert.All(victims, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        Assert.Equal(victims.Count, batches.Count);
        Assert.NotNull(batches[0]);
        Assert.All(batches, batch => Assert.Same(batches[0], batch));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BotsChooseTheBestOpposingPermanentOrLeaveTheSlotEmpty(bool shipped, bool noEnemy)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, shipped
            ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent());
        var own = game.Place(game.Alice, "Serra Angel");
        var smaller = game.Place(noEnemy ? game.Alice : game.Bob, "Grizzly Bears");
        var larger = game.Place(noEnemy ? game.Alice : game.Bob, "Craw Wurm");
        game.Enter(game.Alice, "Werefox Bodyguard");

        await game.ResolveAsync();

        Assert.Equal(noEnemy ? ZoneType.Battlefield : ZoneType.Exile, larger.Zone);
        Assert.Equal(ZoneType.Battlefield, smaller.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BotsDeclineAnOptionalOwnExileAndGiveUpTheSmallerCreatureWhenRequired(bool shipped, bool optional)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, shipped
            ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent());
        var smaller = game.Place(game.Alice, "Grizzly Bears");
        var attacker = game.Place(game.Alice, "Serra Angel");
        var fixture = CardDefinition.Enchantment("Fixture source", "").WithAbility(
            new TriggeredAbilityDef(new TriggerDef.EntersSelf("this enchantment"),
                new EffectDef.Exile(new Affected.Target(0)) { UntilSourceLeaves = "this enchantment" },
                Seq.Of(TargetSpec.Target("target creature you control"))) { Optional = optional }).Build();
        game.Enter(game.Alice, DefinitionBuild.Build(fixture, game.Alice));

        await game.ResolveAsync();

        Assert.Equal(optional ? ZoneType.Battlefield : ZoneType.Exile, smaller.Zone);
        Assert.Equal(ZoneType.Battlefield, attacker.Zone);
    }

    [Theory]
    [InlineData("this artifact", "Artifact")]
    [InlineData("this Aura", "Enchantment — Aura")]
    [InlineData("this Vehicle", "Artifact — Vehicle")]
    [InlineData("Fixture", "Legendary Creature — Human")]
    [InlineData("~", "Enchantment")]
    public void TheDurationPreservesItsPrintedReference(string reference, string typeLine)
    {
        var card = new CardEntity { Name = "Fixture, Holder", TypeLine = typeLine };
        var grammar = Grammar.Engine.Start(card);
        var family = new ExileEffectFamily();
        var instruction = $"exile target nonland permanent until {reference} leaves the battlefield";

        var effect = family.Read(new Phrase(instruction, card), grammar);

        Assert.NotNull(effect);
        Assert.Equal(reference, effect.UntilSourceLeaves);
        Assert.Equal(instruction, family.Render(effect, grammar));
    }

    [Fact]
    public void AForeignDurationDoesNotReadOrDeclareATarget()
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Enchantment" };
        var grammar = Grammar.Engine.Start(card);

        Assert.Null(new ExileEffectFamily().Read(
            new Phrase("exile target creature until target enchantment you control leaves the battlefield", card), grammar));
        Assert.Empty(grammar.Targets);
    }

    [Fact]
    public void ASorceryCannotUseItsOwnDepartureAsACondition()
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery" };
        var grammar = Grammar.Engine.Start(card);

        Assert.Null(new ExileEffectFamily().Read(
            new Phrase("exile target creature until ~ leaves the battlefield", card), grammar));
        Assert.Empty(grammar.Targets);
    }

    [Fact]
    public async Task ATargetThatChangesSidesIsNoLongerLegal()
    {
        using var game = new TestGame();
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([victim]);
        game.Enter(game.Alice, "Malfunctioning Holodeck");
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context()));
        victim.ChangeController(game.Alice);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, victim.Zone);
        Assert.Same(game.Alice, victim.Controller);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATargetThatGainsHexproofOrPhasesOutIsNoLongerLegal(bool phasesOut)
    {
        using var game = new TestGame();
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([victim]);
        game.Enter(game.Alice, "Malfunctioning Holodeck");
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context()));
        if (phasesOut) PhaseGroups.Apply([victim], []);
        else EffectDef.GrantKeywords.GrantTo(victim, "Hexproof");

        await game.ResolveAsync();

        if (phasesOut) PhaseGroups.Apply([], [victim]);
        Assert.True(victim.IsPresentOnBattlefield);
        Assert.Same(game.Bob, victim.Controller);
    }

    [Fact]
    public async Task TheDurationAndLinkSurviveAForkIndependently()
    {
        using var game = new TestGame();
        var fixture = CardDefinition.Enchantment("Exile link fixture", "").WithAbility(
            new TriggeredAbilityDef(new TriggerDef.EntersSelf("this enchantment"),
                new EffectDef.Exile(new Affected.Target(0)) { ForLinked = true, UntilSourceLeaves = "this enchantment" },
                Seq.Of(TargetSpec.Creature()))).Build();
        var victim = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([victim]);
        var source = (Card)game.Enter(game.Alice, DefinitionBuild.Build(fixture, game.Alice));
        await game.ResolveAsync();
        var original = ResolutionContext.For(game.Alice, null, null, chosenTargets: null);
        Assert.Same(victim, Assert.Single(original.ExiledWith(source)));

        var fork = PutCountersCostInAGameTests.Fork(game.Game);
        using (fork.Driver.Open())
        {
            var copy = (Card)fork.State.CardMap[source.InstanceId];
            var held = fork.State.CardMap[victim.InstanceId];
            var resolution = ResolutionContext.For(fork.State.PlayerFor(game.Alice), null, null, chosenTargets: null);
            Assert.Same(held, Assert.Single(resolution.ExiledWith(copy)));
            await fork.Game.Services.Zones.MoveCardsToAsync([new ZoneMove(copy, ZoneType.Graveyard)], resolution);
            Assert.Equal(ZoneType.Battlefield, held.Zone);
        }

        Assert.Equal(ZoneType.Exile, victim.Zone);
        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
    }

    [Fact]
    public async Task ASourceExiledByItsOwnInstructionReturnsWithTheRest()
    {
        using var game = new TestGame();
        var effect = new EffectDef.Exile(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Artifact))))
            { UntilSourceLeaves = "this artifact" };
        var fixture = CardDefinition.Artifact("Exile batch fixture", "").WithAbility(
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}")), [], effect, TimingDef.AnyTime)).Build();
        var victim = (Card)game.Place(game.Bob, "Sol Ring");
        var source = (Card)game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice));
        var oldSource = source.Ref;
        var oldVictim = victim.Ref;
        game.AddMana(game.Alice, "1");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
        Assert.NotEqual(oldSource, source.Ref);
        Assert.NotEqual(oldVictim, victim.Ref);
    }
}
