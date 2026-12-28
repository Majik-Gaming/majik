using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.Zones;
using static Majik.Core.Api.Tests.Families.AdditionalTriggerFiringsInAGameTests;
using static Majik.Core.Api.Tests.Families.AdditionalEntryTriggerFiringsInAGameTests;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class PhasedLayersInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnAnthemPausesAndResumesWithoutRestamping(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var anthem = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var stamp = anthem.Timestamp;
        Assert.Equal(3, bear.Power);

        for (var cycle = 0; cycle < 3; cycle++)
        {
            anthem.SetPhasedStatus(new(game.Alice.Id));
            game.Services.Effects.Prune();
            Assert.Equal(2, bear.Power);

            anthem.SetPhasedStatus(null);
            Assert.Equal(3, bear.Power);
            Assert.Equal(stamp, anthem.Timestamp);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void EquipmentAndItsHostAreOnlyVisibleWhilePresent(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var gear = (Permanent)game.Place(game.Alice, "Bonesplitter");
        gear.AttachTo(bear);
        Assert.Equal(4, bear.Power);

        gear.SetPhasedStatus(new(game.Alice.Id));
        game.Services.Effects.Prune();
        Assert.Equal(2, bear.Power);
        Assert.Empty(bear.Attachments);
        gear.SetPhasedStatus(null);
        Assert.Equal(4, bear.Power);
        Assert.Same(gear, Assert.Single(bear.Attachments));

    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnAttachmentCannotSeeItsPhasedHost(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var gear = (Permanent)game.Place(game.Alice, "Bonesplitter");
        gear.AttachTo(bear);
        bear.SetPhasedStatus(new(game.Alice.Id));
        Assert.Null(gear.AttachedTo);
        bear.SetPhasedStatus(null);
        Assert.Same(bear, gear.AttachedTo);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void OnlyTheDurationThatTracksTheMissingSourceEnds(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Forest");
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var effects = game.Services.Effects;
        effects.Register(PtEffects.Pump(bear, 4, 4, new DurationDef.Conditional(
            [new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)]), source, game.Alice));
        effects.Register(PtEffects.PumpUntilEndOfTurn(bear, 2, 2));
        Assert.Equal(8, bear.Power);

        source.SetPhasedStatus(new(game.Alice.Id));
        Assert.Equal(4, bear.Power);
        source.SetPhasedStatus(null);
        Assert.Equal(4, bear.Power);

        bear.SetPhasedStatus(new(game.Alice.Id));
        effects.Prune();
        effects.Register(PtEffects.PumpUntilEndOfTurn(bear, 10, 10));
        bear.SetPhasedStatus(null);
        Assert.Equal(4, bear.Power);

        bear.SetPhasedStatus(new(game.Alice.Id));
        effects.ExpireEndOfTurn();
        bear.SetPhasedStatus(null);
        Assert.Equal(2, bear.Power);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AllNamedReadsUseTheOneFrozenViewUntilTheSourceReturns(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var anthem = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        bear.Counters.Add(CounterType.PlusOnePlusOne);
        var named = new TriggeringObject(bear, bear.Ref);
        Assert.Equal(4, bear.Power);

        bear.SetPhasedStatus(new(game.Alice.Id));
        anthem.SetPhasedStatus(new(game.Alice.Id));
        bear.ChangeController(game.Bob);
        var frozen = Assert.IsType<ObjectSnapshot>(game.Game.CurrentOrLastKnown(bear.Ref));
        Assert.Equal(4, frozen.Power);
        Assert.Same(frozen, ObjectViews.Of(bear, bear.Ref));
        Assert.Same(game.Alice, named.BattlefieldControllerIn(game.Game));
        Assert.Null(named.OnTheBattlefield);
        Assert.False(named.HasStayedIn(ZoneType.Battlefield));
        Assert.Equal((4, 4), ObjectViews.EntrantBodyOf(named));
        Assert.Same(frozen, DamageSourceInfo.Of(bear, bear.Ref)!.LastKnown);
        Assert.Null(game.Game.LastKnown(bear.Ref));

        bear.SetPhasedStatus(null);
        Assert.Equal(3, game.Game.CurrentOrLastKnown(bear.Ref)!.Power);
        Assert.Same(game.Bob, named.BattlefieldControllerIn(game.Game));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnAbilityGrantKeepsTheAbilityOnItsRetainedBearer(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var gear = (Permanent)game.Place(game.Alice, "Bonesplitter");
        gear.AttachTo(bear);
        var grant = AbilityEffects.AttachedHas(gear, GrantedAbility.Other("test ability",
            target => new KeywordAbility("Flying", target, game.Alice)));
        game.Services.Effects.Register(grant);
        var ability = Assert.Single(grant.GrantedTo(bear));

        // CR 702.26g. The Equipment goes and comes back along with its bearer.
        PhaseGroups.Apply([bear], []);
        Assert.True(gear.IsPhasedOut);
        Assert.False(grant.IsLive());
        game.Services.Effects.Prune();
        Assert.Same(ability, Assert.Single(grant.GrantedTo(bear)));

        PhaseGroups.Apply([], [bear]);
        Assert.Same(ability, Assert.Single(grant.GrantedTo(bear)));
        Assert.Contains(ability, bear.Abilities);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ExtraLandfallFiringsResumeAfterPruningWhileTheRuleWasAbsent(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = (Permanent)Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Land));
        Watch(game, TriggerDef.ObjectEnters.Landfall);
        var effects = game.Services.Effects;
        var registered = Assert.Single(effects.RegisteredEffects, e => ReferenceEquals(e.StandingSource, source));

        await Landfall();
        Assert.Equal(22, game.Alice.LifeTotal);
        source.SetPhasedStatus(new(game.Alice.Id));
        effects.Prune();
        Assert.False(effects.IsInForce(registered));
        Assert.Equal(0, effects.AdditionalLandfallRules(game.Alice));
        await Landfall();
        Assert.Equal(23, game.Alice.LifeTotal);

        source.SetPhasedStatus(null);
        Assert.Same(registered, Assert.Single(effects.RegisteredEffects, e => ReferenceEquals(e.StandingSource, source)));
        await Landfall();
        Assert.Equal(25, game.Alice.LifeTotal);

        async Task Landfall()
        {
            game.Enter(game.Alice, "Forest");
            await game.ResolveAsync();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnOlderLibraryPermissionAndAnEntryReplacementPause(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var replacement = (Permanent)game.Place(game.Alice, "Authority of the Consuls");
        ZonePlayPermissions.WhileOnBattlefield(source, new ZonePlayPermission
        {
            From = ZoneType.Library,
            TopVisibility = LibraryTopVisibility.Controller,
        });
        Assert.Equal(LibraryTopVisibility.Controller, LibraryTopPlayPermissions.VisibilityOfTop(game.Alice));
        Assert.True(((Permanent)game.Enter(game.Bob, "Grizzly Bears")).IsTapped);

        source.SetPhasedStatus(new(game.Alice.Id));
        replacement.SetPhasedStatus(new(game.Alice.Id));
        Assert.Equal(LibraryTopVisibility.Hidden, LibraryTopPlayPermissions.VisibilityOfTop(game.Alice));
        Assert.False(((Permanent)game.Enter(game.Bob, "Grizzly Bears")).IsTapped);

        source.SetPhasedStatus(null);
        replacement.SetPhasedStatus(null);
        Assert.Equal(LibraryTopVisibility.Controller, LibraryTopPlayPermissions.VisibilityOfTop(game.Alice));
        Assert.True(((Permanent)game.Enter(game.Bob, "Grizzly Bears")).IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnOrdinaryGoadCanExpireWhileItsCreatureIsAway(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        Assert.True(game.Game.Goad(game.Bob, bear));
        Assert.NotEqual(0u, Game.Game.GoadersOf(bear));

        bear.SetPhasedStatus(new(game.Alice.Id));
        Assert.False(game.Game.Goad(game.Bob, bear));
        Assert.Equal(0u, Game.Game.GoadersOf(bear));
        Assert.NotEqual(0u, bear.LiveState.OrdinaryGoaders);
        game.Game.ExpireGoads(game.Bob);
        bear.SetPhasedStatus(null);

        Assert.Equal(0u, Game.Game.GoadersOf(bear));
    }
}
