using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class WatchedActionsInAGameTests
{
    // A positive look can occur without moving cards (CR 701.22b-d and 701.25c-d).
    [Theory]
    [InlineData(2, LibraryOperation.Scry, 1, 0, 1)]
    [InlineData(4, LibraryOperation.Surveil, 1, 1, 1)]
    [InlineData(4, LibraryOperation.Surveil, 0, 0, 0)]
    public async Task EmptyLibraryLooksTriggerOnlyForAPositiveAmount(int seats, LibraryOperation operation,
        int count, int surveilFirings, int eitherFirings)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var surveil = Watcher(game, you, WatchedAction.Surveil);
        var either = Watcher(game, you, WatchedAction.ScryOrSurveil);
        var other = Watcher(game, game.Players[^1], WatchedAction.ScryOrSurveil);
        var life = you.LifeTotal;
        var events = game.Record<KeywordActionEvent>();
        var spell = Spell(game, you, default, new EffectDef.LibraryLook(operation, QuantityDef.Of(count)));

        Assert.True(await game.CastAsync(you, spell));
        var resolutions = game.Record<StackObjectResolvedEvent>();
        await game.ResolveAsync();

        Assert.Equal(eitherFirings, events.Count);
        Assert.All(events, evt =>
        {
            Assert.Same(you, evt.Player);
            Assert.Empty(evt.Objects);
        });
        Assert.Equal(surveilFirings, ResolutionsOf(resolutions, surveil));
        Assert.Equal(eitherFirings, ResolutionsOf(resolutions, either));
        Assert.Equal(0, ResolutionsOf(resolutions, other));
        Assert.Equal(life + surveilFirings + eitherFirings, you.LifeTotal);
    }

    [Theory]
    [InlineData(2, WatchedAction.Explore)]
    [InlineData(4, WatchedAction.Connive)]
    public async Task TheCreatureControllerWatchesEvenWhenAnOpponentCastsTheSpell(int seats, WatchedAction action)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var opponent = game.Players[^1];
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        var yours = Watcher(game, you, action);
        var theirs = Watcher(game, opponent, action);
        var top = game.Place(you, "Island", ZoneType.Library);
        var opposingTop = game.Place(opponent, "Mountain", ZoneType.Library);
        var life = you.LifeTotal;
        var completions = game.Record<KeywordActionEvent>();
        var kind = action == WatchedAction.Explore
            ? (KeywordActionKind)new KeywordActionKind.Explore() : new KeywordActionKind.Connive();
        var spell = Spell(game, opponent, Seq.Of(TargetSpec.Creature()), new EffectDef.KeywordAction(kind, new Affected.Target(0)));

        Assert.True(await game.CastAsync(opponent, spell, creature));
        var resolutions = game.Record<StackObjectResolvedEvent>();
        await game.ResolveAsync();

        var completed = Assert.Single(completions);
        Assert.Same(you, completed.Player);
        Assert.Same(creature, Assert.Single(completed.Objects));
        Assert.Equal(1, ResolutionsOf(resolutions, yours));
        Assert.Equal(0, ResolutionsOf(resolutions, theirs));
        Assert.Equal(life + 1, you.LifeTotal);
        Assert.Equal(action == WatchedAction.Explore ? ZoneType.Hand : ZoneType.Graveyard, top.Zone);
        Assert.Equal(ZoneType.Library, opposingTop.Zone);
    }

    // CR 701.44c: use the last controller when the creature has left.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDepartedExplorerUsesItsLastControllersLibraryAndWatcher(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var opponent = game.Players[^1];
        var yours = Watcher(game, you, WatchedAction.Explore);
        var theirs = Watcher(game, opponent, WatchedAction.Explore);
        var top = game.Place(you, "Island", ZoneType.Library);
        var opposingTop = game.Place(opponent, "Mountain", ZoneType.Library);
        var scout = game.Enter(opponent, "Cenote Scout");
        scout.ChangeController(you);
        var subject = scout.Ref;
        game.Leave(scout, ZoneType.Graveyard);
        var completions = game.Record<KeywordActionEvent>();
        var resolutions = game.Record<StackObjectResolvedEvent>();

        await game.ResolveAsync();

        var explored = Assert.Single(completions, evt => evt.Action == KeywordActionFamilies.Explore);
        Assert.Same(you, explored.Player);
        Assert.Equal(subject, explored.Subject);
        Assert.Equal(1, ResolutionsOf(resolutions, yours));
        Assert.Equal(0, ResolutionsOf(resolutions, theirs));
        Assert.Equal(ZoneType.Hand, top.Zone);
        Assert.Equal(ZoneType.Library, opposingTop.Zone);
        Assert.Equal(ZoneType.Graveyard, scout.Zone);
    }

    // CR 603.3: put both triggers on the stack the next time a player would get priority.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothExplorersPutTheirFiringsOnTheStackAfterTheWholeSpell(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var second = (Permanent)game.Place(you, "Hill Giant");
        var watcher = Watcher(game, you, WatchedAction.Explore);
        var life = you.LifeTotal;
        var completions = game.Record<KeywordActionEvent>();
        var spell = Spell(game, you, Seq.Of(TargetSpec.Creature(), TargetSpec.Creature()),
            new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.KeywordAction(new KeywordActionKind.Explore(), new Affected.Target(0)),
                new EffectDef.KeywordAction(new KeywordActionKind.Explore(), new Affected.Target(1)),
                new EffectDef.GainLife(QuantityDef.Of(2)))));
        var atFiring = new List<(int Explorers, int Life)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(evt =>
        {
            if (evt.StackObject is TriggeredAbility ability && ability.Source == watcher)
                atFiring.Add((completions.Count, you.LifeTotal));
        });

        Assert.True(await game.CastAsync(you, spell, first, second));
        await game.ResolveAsync();

        Assert.Collection(completions, evt => Assert.Same(first, Assert.Single(evt.Objects)),
            evt => Assert.Same(second, Assert.Single(evt.Objects)));
        Assert.Equal(new[] { (2, life + 2), (2, life + 2) }, atFiring);
        Assert.Equal(life + 4, you.LifeTotal);
    }

    private static int ResolutionsOf(IEnumerable<StackObjectResolvedEvent> events, Permanent watcher) =>
        events.Count(evt => evt.StackObject is TriggeredAbility ability && ability.Source == watcher);

    private static Permanent Watcher(TestGame game, Player player, WatchedAction action) =>
        (Permanent)game.Place(player, DefinitionBuild.Build(CardDefinition.Enchantment("Action watcher", "{1}")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.ActionCompleted(action),
                new EffectDef.GainLife(QuantityDef.Of(1)))).Build(), player));

    private static ICard Spell(TestGame game, Player caster, Seq<TargetSpec> targets, EffectDef effect)
    {
        game.SetTurn(caster);
        game.AddMana(caster, "G");
        return game.Place(caster, DefinitionBuild.Build(CardDefinition.Sorcery("Action spell", "{G}")
            .WithSpell(new SpellDef(targets, effect)).Build(), caster), ZoneType.Hand);
    }
}
