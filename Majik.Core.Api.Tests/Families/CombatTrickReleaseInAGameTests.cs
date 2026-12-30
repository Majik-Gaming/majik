using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatTrickReleaseInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCounterPrecedesTheTemporaryKeywordsAndTheUntap(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var target = Ready(game, game.Alice, "Hill Giant");
        target.Tap();
        string[] keywords = ["Reach", "Trample", "Indestructible"];
        var observations = new List<(bool Tapped, int Counters, int Keywords)>();
        void Observe() => observations.Add((target.IsTapped, target.Counters.Count(CounterType.PlusOnePlusOne),
            keywords.Count(target.HasEffectiveKeyword)));
        game.Services.EventBus.Subscribe<CounterAddedEvent>(added => { if (added.Target == target) Observe(); });
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(untapped => { if (untapped.Permanent == target) Observe(); });
        await ScenarioKit.Cast(game, game.Alice, "Biosynthic Burst", "1G", target);
        await game.ResolveAsync();
        Assert.Equal([(true, 1, 0), (false, 1, 3)], observations);
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.All(keywords, keyword => Assert.False(target.HasEffectiveKeyword(keyword)));
    }

    // CR 608.2c, 704.3, 704.5f: the tap is part of resolution, even after toughness has fallen to zero.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCreatureTapsBeforeItDiesForZeroToughness(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var target = Ready(game, game.Players[^1], "Elite Vanguard");
        var atTap = new List<(bool Present, int Toughness)>();
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(tapped =>
        {
            if (tapped.Permanent == target) atTap.Add((target.IsPresentOnBattlefield, target.GetEffectiveToughness()));
        });
        await ScenarioKit.Cast(game, game.Alice, "Stabbing Pain", "B", target);
        await game.ResolveAsync();
        Assert.Equal([(true, 0)], atTap);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    // CR 506.4: tapping a vigilant attacker after declaration leaves it in combat.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TappingAnAttackerDoesNotPreventItsCombatDamage(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var (you, foe) = (game.Alice, game.Bob);
        var attacker = Ready(game, you, "Serra Angel");
        var trick = game.Place(foe, "Stabbing Pain", ZoneType.Hand);
        game.Script(you).QueueAttackers(new CombatPlan([new(attacker, foe)]));
        game.Script(foe).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.False(attacker.IsTapped);
            game.AddMana(foe, "B");
            game.Script(foe).QueueTargets([attacker]);
            return new PriorityAction.CastSpell(trick, []);
        });
        await game.RunTurnAsync(you);
        Assert.Equal((ZoneType.Graveyard, true, 17), (trick.Zone, attacker.IsTapped, foe.LifeTotal));
    }

    // CR 506.4, 509.1a: untapping does not remove the attacker and it can block before its controller's next untap.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheUntappedAttackerDealsDamageAndBlocksOnTheNextTurn(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var (you, foe) = (game.Alice, game.Bob);
        var attacker = Ready(game, you, "Hill Giant");
        var nextAttacker = Ready(game, foe, "Grizzly Bears");
        var trick = game.Place(you, "Savage Surge", ZoneType.Hand);
        game.Script(you).QueueAttackers(new CombatPlan([new(attacker, foe)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.True(attacker.IsTapped);
            game.AddMana(you, "1G");
            game.Script(you).QueueTargets([attacker]);
            return new PriorityAction.CastSpell(trick, []);
        });
        await game.RunTurnAsync(you, 2);
        Assert.Equal(ZoneType.Graveyard, trick.Zone);
        Assert.Equal(15, foe.LifeTotal);
        Assert.False(attacker.IsTapped);
        Assert.Equal(3, attacker.GetEffectivePower());
        game.Script(foe).QueueAttackers(new CombatPlan([new(nextAttacker, you)]));
        game.Script(you).QueueBlockers(new BlockPlan([new(attacker, nextAttacker)]));
        await game.RunTurnAsync(foe, 3);
        Assert.Equal(20, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, nextAttacker.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASourceAttackingAloneCannotTargetItself(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var source = Ready(game, game.Alice, "Bazaar Krovod");
        var bystander = Ready(game, game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Empty(game.Services.Stack.GetAll());
            Assert.Equal((5, 3), (source.GetEffectiveToughness(), bystander.GetEffectiveToughness()));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
        Assert.True(source.IsTapped);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    // CR 707.10: a copy controlled by another player can choose one of the original player's other attackers.
    [Fact]
    public async Task AnotherPlayersCopyCanTargetAnAttackerItDoesNotControl()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var copier = game.Players[^1];
        var source = Ready(game, you, "Bazaar Krovod");
        var first = Ready(game, you, "Hill Giant");
        var second = Ready(game, you, "Serra Angel");
        game.Script(you).QueueAttackers(new CombatPlan([new(source, game.Bob), new(first, game.Bob), new(second, copier)]));
        game.Script(you).QueueTargets([first]);
        var copied = false;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, view =>
        {
            var stack = game.Services.Stack;
            var trigger = Assert.IsType<TriggeredAbility>(stack.Top);
            var entry = new StackEntry(trigger, stack.TopEntryId!.Value);
            OntoTheStack.CopyTriggeredMode(stack, entry, copier, game.Services.EventBus);
            var copy = Assert.IsType<TriggeredAbility>(stack.Top);
            Assert.Same(copier, copy.Controller);
            Assert.False(second.IsTapped);
            var change = new TargetChange(copy, view);
            Assert.False(change.TryReplace(0, source, game.Services.EventBus));
            Assert.True(change.TryReplace(0, second, game.Services.EventBus));
            game.Leave(source, ZoneType.Exile);
            copied = true;
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal((false, 5), (first.IsTapped, first.GetEffectiveToughness()));
            Assert.Equal((false, 6), (second.IsTapped, second.GetEffectiveToughness()));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.True(copied);
        Assert.Equal((17, 16), (game.Bob.LifeTotal, copier.LifeTotal));
        Assert.Equal((3, 4), (first.GetEffectiveToughness(), second.GetEffectiveToughness()));
    }

    // CR 208.2a, 604.3: the printed ability still counts the battlefield from outside it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheShadowCountFollowsEachCreatureAcrossZonesAndKeywordChanges(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var warlord = (Permanent)game.Place(you, "Dauthi Warlord", ZoneType.Hand);
        var other = Ready(game, game.Players[^1], "Grizzly Bears");
        Assert.Equal((0, 1), warlord.CardPowerAndToughness());
        game.Services.Effects.Register(AbilityEffects.Grant(other, "Shadow"));
        Assert.Equal((1, 1), warlord.CardPowerAndToughness());
        game.AddMana(you, "1B");
        Assert.True(await game.CastAsync(you, warlord));
        Assert.Equal((1, 1), warlord.CardPowerAndToughness());
        await game.ResolveAsync();
        Assert.Equal(2, warlord.GetEffectivePower());
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(warlord, "Shadow"));
        Assert.Equal(1, warlord.GetEffectivePower());
        game.Leave(other, ZoneType.Exile);
        Assert.Equal(0, warlord.GetEffectivePower());
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal(1, warlord.GetEffectivePower());
        game.Leave(warlord, ZoneType.Graveyard);
        Assert.Equal((0, 1), warlord.CardPowerAndToughness());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheShadowCountGameRejectsAnAbsentOrControllerOnlyCount(bool missing)
    {
        await TheShadowCountFollowsEachCreatureAcrossZonesAndKeywordChanges(4);
        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != "Dauthi Warlord") return definition;
            var face = Assert.Single(definition.Faces);
            var count = Assert.Single(face.Abilities.OfType<CountedPowerToughnessDef>());
            var selector = Assert.IsType<ZoneSelector>(Assert.IsType<Quantity.CountOf>(count.Power).Selector);
            var abilities = face.Abilities.Where(ability => ability != count).ToList();
            if (!missing)
                abilities.Add(count with { Power = new Quantity.CountOf(Selector.Permanents(selector.Filter & ObjectFilter.YouControl)) });
            return new CardDefinition(definition.Name, definition.Layout, Seq.Of(new FaceDef(face.Printed, Seq.Of(abilities.ToArray()))),
                definition.DefinitionKey);
        });

        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => TheShadowCountFollowsEachCreatureAcrossZonesAndKeywordChanges(4));
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }
}
