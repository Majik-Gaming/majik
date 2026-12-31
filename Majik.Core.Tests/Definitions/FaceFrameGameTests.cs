using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

public sealed class FaceFrameGameTests
{
    [Fact]
    public async Task DiscardPaysAtActivation_ThenTheControllerPlaysTheExiledCardsUntilCleanup()
    {
        using var game = new TestGame();
        var controller = game.Bob;
        var definition = CardDefinition.Artifact("Fixture Horn", "{4}{R}")
            .Activated(cost => cost.Discard(), _ => { }, new EffectDef.ExileTopForPlay(2));
        var horn = (Artifact)DefinitionBuild.Build(definition, game.Alice);
        game.Place(controller, horn);
        var ability = horn.Abilities.OfType<ActivatedAbility>().Single();
        game.SetTurn(game.Alice);
        (await game.ActivateAsync(controller, ability)).Should().BeFalse();
        var spare = game.Place(controller, "Forest", ZoneType.Hand);
        var first = game.Place(controller, "Mountain", ZoneType.Library);
        var second = game.Place(controller, "Lightning Bolt", ZoneType.Library);
        var moved = new List<CardMovedEvent>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(moved.Add);
        (await game.ActivateAsync(controller, ability)).Should().BeTrue();
        spare.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Zones.MoveCard(horn, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();
        moved.Where(e => e.FromZone == ZoneType.Library && e.ToZone == ZoneType.Exile)
            .Select(e => e.Card).Should().BeEquivalentTo([first, second]);
        first.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(controller);
        second.RuntimeExileCastAllowedCaster.Should().BeSameAs(controller);
        await game.BeginStepAsync(StepStateType.Cleanup);
        first.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        second.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ExileAndPlayUntilNextTurn_ExpiresAtTheResolvingControllersNextCleanup(int seats, bool ownTurn)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var controller = game.Players[^1];
        var source = PrepareExileAbility(game, controller);
        var land = game.Place(controller, "Mountain", ZoneType.Library);
        var creature = game.Place(controller, "Grizzly Bears", ZoneType.Library);
        var remainder = game.Place(controller, "Island", ZoneType.Library);
        var opposingCard = game.Place(game.Alice, "Plains", ZoneType.Library);
        game.SetTurn(ownTurn ? controller : game.Alice);
        (await game.ActivateAsync(controller, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();

        controller.Zones.Exile.GetCards().Should().Equal(land, creature);
        remainder.Zone.Should().Be(ZoneType.Library);
        opposingCard.Zone.Should().Be(ZoneType.Library);
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(controller);
        creature.RuntimeExileCastAllowedCaster.Should().BeSameAs(controller);
        await game.BeginStepAsync(StepStateType.Cleanup);
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(controller);
        creature.RuntimeExileCastAllowedCaster.Should().BeSameAs(controller);

        var turn = 2;
        if (ownTurn) await game.RunTurnAsync(game.Alice, turn++);
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(controller);
        creature.RuntimeExileCastAllowedCaster.Should().BeSameAs(controller);
        await game.RunTurnAsync(controller, turn);
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        creature.RuntimeExileCastAllowedCaster.Should().BeNull();
        controller.Zones.Exile.GetCards().Should().Equal(land, creature);
    }

    [Fact]
    public async Task ExiledLandAndCreatureUseNormalPlayTimingAndPayment()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var controller = game.Players[^1];
        var source = PrepareExileAbility(game, controller);
        var land = game.Place(controller, "Mountain", ZoneType.Library);
        var creature = game.Place(controller, "Grizzly Bears", ZoneType.Library);
        game.SetTurn(game.Alice);
        (await game.ActivateAsync(controller, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        var playLand = new PriorityAction.PlayLand(land);
        var cast = new PriorityAction.CastSpell(creature, [], AlternativeCost:
            new ExileCastAlternativeCost("from exile", creature.RuntimeExileCastCost!));
        (await game.ActAsync(controller, playLand)).Should().BeFalse();
        (await game.ActAsync(controller, cast)).Should().BeFalse();
        await game.BeginStepAsync(StepStateType.Cleanup);
        game.SetTurn(controller, turn: 2);

        (await game.ActAsync(controller, cast)).Should().BeFalse("the play permission does not pay its cost");
        (await game.ActAsync(controller, playLand)).Should().BeTrue();
        land.Zone.Should().Be(ZoneType.Battlefield);
        var otherLand = game.Place(controller, "Plains", ZoneType.Hand);
        (await game.ActAsync(controller, new PriorityAction.PlayLand(otherLand))).Should().BeFalse();
        game.AddMana(controller, "1G");
        (await game.ActAsync(controller, cast)).Should().BeTrue();
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AShortLibraryGrantsPermissionOnlyToCardsThatArriveInExile(bool hasCard, bool redirect)
    {
        using var game = new TestGame();
        var controller = game.Alice;
        var source = PrepareExileAbility(game, controller);
        var top = hasCard ? game.Place(controller, "Forest", ZoneType.Library) : null;
        if (redirect)
            game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == top && move.ToZone == ZoneType.Exile,
                (move, _) => move with { ToZone = ZoneType.Graveyard }));
        var moves = game.Record<CardMovedEvent>();

        (await game.ActivateAsync(controller, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        moves.Count(move => move.FromZone == ZoneType.Library).Should().Be(hasCard ? 1 : 0);
        if (top is null) return;
        top.Zone.Should().Be(redirect ? ZoneType.Graveyard : ZoneType.Exile);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(redirect ? null : controller);
        top.RuntimeExileCastAllowedCaster.Should().BeSameAs(redirect ? null : controller);
    }

    [Fact]
    public async Task AFormerExileObjectsCleanupDoesNotRevokeItsNewGrant()
    {
        using var game = new TestGame();
        var controller = game.Alice;
        var first = PrepareExileAbility(game, controller, ExilePlayExpiry.EndOfTurn);
        var second = PrepareExileAbility(game, controller);
        var land = game.Place(controller, "Mountain", ZoneType.Library);
        (await game.ActivateAsync(controller, first.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        var oldRef = land.Ref;

        game.Services.Zones.MoveCard(land, ZoneType.Exile, ZoneType.Library);
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        (await game.ActivateAsync(controller, second.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        land.Ref.Should().NotBe(oldRef);
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(controller);
        await game.BeginStepAsync(StepStateType.Cleanup);
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(controller);

        game.Place(controller, "Forest", ZoneType.Library);
        await game.RunTurnAsync(controller, 2);
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForksKeepTheirOwnNextTurnGrantAndExpiry(bool stacked)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var controller = game.Players[^1];
        var definition = CardDefinition.Creature("Fixture Exile Guide", "{2}", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),
                new EffectDef.ExileTopForPlay(2) { Expiry = ExilePlayExpiry.EndOfYourNextTurn }));
        var card = game.Place(controller, "Forest", ZoneType.Library);
        game.Place(controller, "Mountain", ZoneType.Library);
        game.Place(controller, "Island", ZoneType.Library);
        game.SetTurn(game.Alice);
        game.Enter(controller, (Creature)DefinitionBuild.Build(definition, controller));
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        using var before = new GameCopy(game);
        await before.ResolveAsync();
        before.Of(card).RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(before.Of(controller));
        card.Zone.Should().Be(ZoneType.Library);
        card.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();

        using var after = before.Fork();
        await after.RunTurnAsync(before.Of(controller), 2);
        after.Of(before.Of(card)).RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        before.Of(card).RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(before.Of(controller));
        card.Zone.Should().Be(ZoneType.Library);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayInOneForkLeavesTheOtherGrantAndBothClocksIntact(bool nextEndStep)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Mountain", "Island"]));
        var you = game.Alice;
        var library = you.Zones.Library.CardsView.Cast<Card>().ToArray();
        var expiry = nextEndStep ? ExilePlayExpiry.UntilYourNextEndStep : ExilePlayExpiry.EndOfYourNextTurn;
        var definition = CardDefinition.Artifact("Exile fixture", "{0}")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.ExileTopForPlay(2) { Expiry = expiry }));
        game.SetTurn(you, StepStateType.End);
        game.Enter(you, (Permanent)DefinitionBuild.Build(definition, you));
        await game.ResolveAsync();

        using var fork = new GameCopy(game);
        fork.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.PlayLand(fork.Of(library[0])));

        var liveClock = Watch(game.Services.EventBus, library[1]);
        var copiedClock = Watch(fork.Services.EventBus, fork.Of(library[1]));
        await fork.RunTurnAsync(you, turn: 3);
        library[0].Zone.Should().Be(ZoneType.Exile);
        library[0].RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(you);
        await game.RunTurnAsync(you, turn: 3);
        var expected = new[] { true, !nextEndStep, false };
        liveClock.Should().Equal(expected);
        copiedClock.Should().Equal(expected);
        library[0].RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        fork.Of(library[0]).Zone.Should().Be(ZoneType.Battlefield);

        static List<bool> Watch(IEventBus bus, Card card)
        {
            var states = new List<bool>();
            bus.Subscribe<StepStartedEvent>(step =>
            {
                if (step.StepType is StepStateType.PreCombatMain or StepStateType.End or StepStateType.Cleanup)
                    states.Add(card.RuntimeExileLandPlayAllowedPlayer is not null);
            });
            return states;
        }
    }

    /// <summary>CR 107.3a: a fork made while the spell waits keeps the announced X; a fork made after it resolved keeps
    /// its own permissions and ends them itself (CR 514.2).</summary>
    [Fact]
    public async Task ForksKeepTheAnnouncedXAndTheirOwnGrants()
    {
        using var game = new TestGame(carol: new(), dave: new());
        foreach (var name in (string[])["Forest", "Mountain", "Island"]) game.Place(game.Alice, name, ZoneType.Library);
        var library = game.Alice.Zones.Library.GetCards().OfType<Card>().ToList();
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Commune with Lava", ZoneType.Hand);
        game.AddMana(game.Alice, "2RR");
        game.Script(game.Alice).QueueX(2);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();

        using var before = new GameCopy(game);
        await before.ResolveAsync();
        library.Take(2).Should().OnlyContain(c => before.Of(c).Zone == ZoneType.Exile
            && before.Of(c).RuntimeExileLandPlayAllowedPlayer == before.Of(game.Alice));
        before.Of(library[2]).Zone.Should().Be(ZoneType.Library);
        library.Should().OnlyContain(c => c.Zone == ZoneType.Library, "the live spell has not resolved");

        using var after = before.Fork();
        await after.RunTurnAsync(before.Of(game.Alice), 2);
        library.Take(2).Should().OnlyContain(c =>
            after.Of(before.Of(c)).RuntimeExileLandPlayAllowedPlayer == null
            && before.Of(c).RuntimeExileLandPlayAllowedPlayer == before.Of(game.Alice));
    }

    private static Artifact PrepareExileAbility(TestGame game, Player controller,
        ExilePlayExpiry expiry = ExilePlayExpiry.EndOfYourNextTurn)
    {
        var effect = new EffectDef.ExileTopForPlay(2) { Expiry = expiry };
        var definition = CardDefinition.Artifact("Fixture Exile Relic", "{2}")
            .Activated(cost => cost.Discard(), _ => { }, effect);
        var source = game.Place(controller, (Artifact)DefinitionBuild.Build(definition, game.Alice));
        game.Place(controller, "Forest", ZoneType.Hand);
        return source;
    }

    [Theory]
    [InlineData("Lightning Bolt", false, false)]
    [InlineData("Forest", true, false)]
    [InlineData("Lightning Bolt", true, true)]
    [InlineData("Lightning Bolt", true, true, true)]
    [InlineData("Llanowar Elves", true, false, false, 6)]
    [InlineData("Colossal Dreadmaw", true, true, false, 6)]
    public async Task ControllerLooksAtTheirOwnUpkeep_AndMayRevealAnyCard(
        string topName, bool reveal, bool transforms, bool twice = false, int minimumCreatureManaValue = 0)
    {
        using var game = new TestGame();
        var types = minimumCreatureManaValue > 0
            ? ObjectFilter.Is(CardType.Creature)
            : ObjectFilter.Is(CardType.Instant) | ObjectFilter.Is(CardType.Sorcery);
        var trigger = new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), new EffectDef.RevealTopIf(
            types, new EffectDef.TransformSelf(), LookFirst: true, MinimumManaValue: minimumCreatureManaValue));
        var definition = CardDefinition.Creature("Fixture Researcher", "{U}", 1, 1).WithAbility(trigger);
        if (twice) definition.WithAbility(trigger);
        var source = (Creature)DefinitionBuild.Build(definition, game.Alice);
        source.MdfcState = new MdfcState(source.Name, "Fixture Insect",
            BackFaceCharacteristics.Creature("Fixture Insect", 3, 2, keywords: ["Flying"]));
        game.Place(game.Bob, source);
        var top = game.Place(game.Bob, topName, ZoneType.Library);
        var events = new List<CardRevealedEvent>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(events.Add);
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.Upkeep);
        source.MdfcState.IsBackFace.Should().BeFalse();
        events.Should().BeEmpty();
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueYesNo(reveal);
        if (twice) game.Script(game.Bob).QueueYesNo(reveal);
        await game.BeginStepAsync(StepStateType.Upkeep);
        top.Zone.Should().Be(ZoneType.Library);
        events.Where(e => e.Viewers is null).Select(e => e.Card).Should().Equal(Enumerable.Repeat(top, reveal ? (twice ? 2 : 1) : 0));
        events.Where(e => e.Viewers is not null).Should().HaveCount(twice ? 2 : 1);
        source.MdfcState.IsBackFace.Should().Be(transforms);
        source.MdfcState.TransformCount.Should().Be(transforms ? 1 : 0);
        source.HasEffectiveKeyword("Flying").Should().Be(transforms);
    }
}
