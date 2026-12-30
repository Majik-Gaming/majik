using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class BattlefieldPresenceInAGameTests
{
    [Fact]
    public async Task AetherVialCannotAddACounterToItsAbsentSource()
    {
        using var game = new TestGame();
        var vial = (Permanent)game.Place(game.Alice, "Aether Vial");
        game.Script(game.Alice).QueueYesNo(true);
        PhaseOutAsTheTriggerIsStacked(game, vial);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(vial.IsPhasedOut);
        Assert.Equal(0, vial.Counters.Count(CounterType.Charge));
    }

    [Fact]
    public async Task JitteCannotAddCountersToItsAbsentSourceAfterCombatDamage()
    {
        using var game = new TestGame();
        var jitte = (Permanent)game.Place(game.Alice, "Umezawa's Jitte");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        jitte.AttachTo(bear);
        PhaseOutAsTheTriggerIsStacked(game, jitte);

        game.Services.EventBus.Publish(new CombatDamageDealtEvent(bear, game.Bob, 2));
        await game.ResolveAsync();

        Assert.True(jitte.IsPhasedOut);
        Assert.Equal(0, jitte.Counters.Count(CounterType.Charge));
    }

    [Fact]
    public async Task KikiJikisDelayedSacrificeMissesItsPhasedOutToken()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var kiki = (Permanent)game.Place(game.Alice, "Kiki-Jiki, Mirror Breaker");
        kiki.ClearSummoningSickness();
        var bear = game.Place(game.Alice, "Grizzly Bears");
        Assert.True(await game.ActivateAsync(game.Alice, kiki.Abilities.OfType<IActivatedAbility>().First(), bear));
        await game.ResolveAsync();
        var token = Assert.IsAssignableFrom<Permanent>(game.Alice.Zones.Battlefield.GetCards()
            .Single(card => card.Name == bear.Name && !ReferenceEquals(card, bear)));
        token.SetPhasedStatus(new(game.Alice.Id));

        await game.BeginStepAsync(StepStateType.End);

        Assert.Equal(ZoneType.Battlefield, token.Zone);
        token.SetPhasedStatus(null);
        Assert.Contains(token, game.Alice.Zones.Battlefield.GetCards());
        await game.BeginStepAsync(StepStateType.End);
        Assert.Contains(token, game.Alice.Zones.Battlefield.GetCards());
    }

    [Fact]
    public async Task EntryReplacementResumesAfterAnUnrelatedMoveWhileItsSourceIsAway()
    {
        using var game = new TestGame();
        var authority = (Permanent)game.Place(game.Alice, "Authority of the Consuls");
        Assert.True(((Permanent)game.Enter(game.Bob, "Grizzly Bears")).IsTapped);

        authority.SetPhasedStatus(new(game.Alice.Id));
        var entrant = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        Assert.False(entrant.IsTapped);
        await game.ResolveAsync();

        authority.SetPhasedStatus(null);
        Assert.True(((Permanent)game.Enter(game.Bob, "Grizzly Bears")).IsTapped);
    }

    [Fact]
    public async Task SunbondCannotAddCountersToItsAbsentBearer()
    {
        using var game = new TestGame();
        var aura = (Permanent)game.Place(game.Alice, "Sunbond");
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        aura.AttachTo(bear);
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (!ReferenceEquals(e.Ability.Source, bear)) return;
            aura.SetPhasedStatus(new(game.Alice.Id));
            bear.SetPhasedStatus(new(game.Alice.Id, aura.Ref));
        });

        game.Alice.GainLife(3);
        await game.ResolveAsync();

        Assert.True(bear.IsPhasedOut);
        Assert.Equal(0, bear.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public void MirrodinsCoreCannotOfferItsManaWhilePhasedOut()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Mirrodin's Core");
        var mana = land.Abilities.OfType<ManaAbility>().First();
        Assert.True(mana.CanActivate());

        land.SetPhasedStatus(new(game.Alice.Id));
        Assert.False(mana.CanActivate());

        land.SetPhasedStatus(null);
        Assert.True(mana.CanActivate());
    }

    [Fact]
    public async Task GetALegUpCountsOnlyCreaturesPresentAtResolution()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Forest");
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var spell = game.Place(game.Alice, "Get a Leg Up", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, spell, bear));
        other.SetPhasedStatus(new(game.Alice.Id));

        await game.ResolveAsync();

        Assert.Equal(3, bear.Power);
    }

    [Fact]
    public async Task VampireHexmagePaysItsSacrificeBeforeItsTargetPhasesOut()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var hexmage = (Permanent)game.Place(game.Alice, "Vampire Hexmage");
        var bearer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        bearer.Counters.Add(CounterType.PlusOnePlusOne);
        Assert.True(await game.ActivateAsync(game.Alice, hexmage.Abilities.OfType<IActivatedAbility>().Single(), bearer));
        Assert.Equal(ZoneType.Graveyard, hexmage.Zone);
        bearer.SetPhasedStatus(new(game.Bob.Id));

        await game.ResolveAsync();

        Assert.Equal(1, bearer.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public void CagedSunsAnthemResumesWithItsSource()
    {
        using var game = new TestGame();
        var sun = (Permanent)game.Place(game.Alice, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var anthem = Assert.Single(game.Services.Effects.RegisteredEffects, effect => ReferenceEquals(effect.Source, sun));
        Assert.Equal(3, bear.Power);

        sun.SetPhasedStatus(new(game.Alice.Id));
        Assert.False(anthem.IsActive());
        Assert.Equal(2, bear.Power);
        game.Enter(game.Bob, "Forest");

        sun.SetPhasedStatus(null);
        Assert.Contains(anthem, game.Services.Effects.RegisteredEffects);
        Assert.Equal(3, bear.Power);
    }


    [Fact]
    public async Task SowersControlEndsWhenItsSourcePhasesOut()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bear]);
        var sower = (Permanent)game.Enter(game.Alice, "Sower of Temptation");
        await game.ResolveAsync();
        Assert.Same(game.Alice, bear.Controller);

        sower.SetPhasedStatus(new(game.Alice.Id));
        await game.ResolveAsync();
        Assert.Same(game.Bob, bear.Controller);

        sower.SetPhasedStatus(null);
        Assert.Same(game.Bob, bear.Controller);
    }

    [Fact]
    public async Task NahirisDelayedReturnMissesThePermanentWhileItIsPhasedOut()
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears"]));
        game.SetTurn(game.Alice);
        var nahiri = (Planeswalker)game.Enter(game.Alice, "Nahiri, the Harbinger");
        nahiri.AddTransientLoyalty(5);
        var ultimate = nahiri.Abilities.OfType<LoyaltyAbility>().Single(ability => ability.LoyaltyChange == -8);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(ultimate, [])));
        await game.ResolveAsync();
        var bear = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Battlefield.GetCards(), card => card.Name == "Grizzly Bears"));
        bear.SetPhasedStatus(new(game.Alice.Id));

        await game.BeginStepAsync(StepStateType.End);

        Assert.True(bear.IsPhasedOut);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
    }


    // CR 614.12, 702.26d. The chosen name belongs to the object. A control effect that ends while the Needle is
    // away registers its ability anew for its owner.
    [Fact]
    public async Task PithingNeedleKeepsItsNameThroughAControlChangeWhileItIsAway()
    {
        using var game = new TestGame();
        game.Script(game.Alice).QueueCardName("Expedition Map");
        var needle = (Permanent)await game.EnterAsync(game.Alice, "Pithing Needle");
        Assert.True(ActivatedAbilityRestrictions.IsNameRestricted("Expedition Map"));
        var effects = game.Services.Effects;
        effects.Register(ControlEffects.GainUntilEndOfTurn(needle, game.Bob));
        Assert.Same(game.Bob, needle.Controller);

        needle.SetPhasedStatus(new(game.Bob.Id));
        effects.ExpireEndOfTurn();
        needle.SetPhasedStatus(null);

        Assert.Same(game.Alice, needle.Controller);
        Assert.True(ActivatedAbilityRestrictions.IsNameRestricted("Expedition Map"));
    }

    private static void PhaseOutAsTheTriggerIsStacked(TestGame game, Permanent source) =>
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, source))
                source.SetPhasedStatus(new(game.Alice.Id));
        });
}
