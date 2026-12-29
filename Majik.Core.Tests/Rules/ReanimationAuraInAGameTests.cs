using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class ReanimationAuraInAGameTests
{
    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Exile)]
    public async Task RemovingTheAuraBeforeItsEntersAbilityCreatesNoLeaveTrigger(ZoneType destination)
    {
        using var game = new TestGame();
        var creature = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var aura = (Permanent)game.Enter(game.Alice, "Animate Dead");
        var sacrifice = game.Record<PermanentSacrificedEvent>();
        aura.AttachedTo.Should().BeSameAs(creature);
        game.Services.Triggers.PendingCount.Should().Be(1);

        game.Leave(aura, destination);

        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();
        game.Services.Triggers.PendingCount.Should().Be(0);
        aura.Zone.Should().Be(destination);
        creature.Zone.Should().Be(ZoneType.Graveyard);
        sacrifice.Should().BeEmpty();
    }

    [Fact]
    public async Task ACounteredEntryAbilityLeavesTheGraveyardAttachmentAndCreatesNoWatch()
    {
        using var game = new TestGame();
        var creature = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var aura = (Permanent)game.Enter(game.Alice, "Animate Dead");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var entry = game.Services.Stack.TargetableOnStack().Should().ContainSingle().Subject;
        var stifle = game.Place(game.Bob, "Stifle", ZoneType.Hand);
        game.AddMana(game.Bob, "U");

        (await game.CastAsync(game.Bob, stifle, entry)).Should().BeTrue();
        await game.ResolveAsync();

        aura.IsPresentOnBattlefield.Should().BeTrue();
        aura.Enchanted.Should().BeSameAs(creature);
        creature.Zone.Should().Be(ZoneType.Graveyard);
        game.Leave(aura, ZoneType.Exile);
        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheWatchKeepsItsControllerAndSacrificesByTheCreaturesController(bool loseAbilities)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var creature = (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var aura = (Permanent)game.Enter(game.Alice, "Animate Dead");
        await game.ResolveAsync();
        creature.ChangeController(game.Carol!);
        aura.ChangeController(game.Players[3]);
        var sacrifice = game.Record<PermanentSacrificedEvent>();
        if (loseAbilities) game.Services.Effects.Register(AbilityEffects.LoseAll(aura));

        game.Leave(aura, ZoneType.Exile);

        game.Services.Triggers.PendingCount.Should().Be(1);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Stack.Top.Should().BeAssignableTo<DelayedTriggeredAbility>()
            .Which.Controller.Should().BeSameAs(game.Alice);
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Graveyard);
        sacrifice.Should().ContainSingle().Which.SacrificingPlayer.Should().BeSameAs(game.Carol);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyCarriesTheWatchOrItsPendingFiring(bool leaveBeforeCopy)
    {
        using var game = new TestGame();
        var creature = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var aura = game.Enter(game.Alice, "Animate Dead");
        await game.ResolveAsync();
        if (leaveBeforeCopy) game.Leave(aura, ZoneType.Exile);
        using var copy = new GameCopy(game);
        var copiedCreature = copy.Of(creature);
        if (!leaveBeforeCopy) await copy.MoveAsync(copy.Of(aura), ZoneType.Exile);

        copy.Services.Triggers.PendingCount.Should().Be(1);
        await copy.ResolveAsync();

        copiedCreature.Zone.Should().Be(ZoneType.Graveyard);
        creature.Zone.Should().Be(ZoneType.Battlefield);
        copy.Services.Triggers.PendingCount.Should().Be(0);
    }

    [Fact]
    public async Task TheAuraPhasesWithItsCreatureAndARealBlinkStartsANewAttachment()
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var aura = (Permanent)game.Enter(game.Alice, "Animate Dead");
        await game.ResolveAsync();
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        PhaseGroups.Apply([first], []);
        aura.IsPhasedOut.Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        PhaseGroups.Apply([], [first]);
        aura.Enchanted.Should().BeSameAs(first);

        var second = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        game.Leave(aura, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, aura);
        game.Services.Triggers.PendingCount.Should().Be(2);
        await game.ResolveAsync();

        sacrifices.Should().ContainSingle().Which.SacrificedCard.Should().BeSameAs(first);
        aura.Enchanted.Should().BeSameAs(second);
        second.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ThePlayersDelayedAbilityCeasesWhenThatPlayerLeavesTheGame()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var creature = (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var aura = (Permanent)game.Enter(game.Alice, "Animate Dead");
        await game.ResolveAsync();
        creature.ChangeController(game.Carol!);
        aura.ChangeController(game.Players[3]);

        Fx.LoseLife(game.Alice, game.Alice.LifeTotal);
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue();
        aura.HasLeftTheGame.Should().BeTrue();
        creature.IsPresentOnBattlefield.Should().BeTrue();
        game.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Should().BeEmpty();
    }
}
