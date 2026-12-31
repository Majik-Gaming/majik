using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.DeckCardBehaviour.BuildContextAurasInAGameTests;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5761 (step 3 of #4206) — Bound in Gold: "Enchant permanent. Enchanted permanent can't attack, block,
/// or crew Vehicles, and its activated abilities can't be activated unless they're mana abilities."
/// Its restrictions are registered as it enters and end as it leaves (CR 611.3a, 400.7). Every Aura
/// is cast or entered in a real game.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class BoundInGoldInAGameTests
{
    private const string Gold = "Bound in Gold";

    /// <summary>A creature with a mana ability and an ability that is not one.</summary>
    private const string Druid = "Devoted Druid";

    private const string Copter = "Smuggler's Copter";

    private static async Task<Permanent> Cast(TestGame game, Permanent host)
    {
        var aura = (Permanent)game.Place(game.Alice, Gold, ZoneType.Hand);
        game.AddMana(game.Alice, "WWW");
        (await game.CastAsync(game.Alice, aura, host)).Should().BeTrue($"{Gold} is cast");
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(host);
        return aura;
    }

    private static ActivatedAbility CrewOf(Permanent vehicle) =>
        vehicle.Abilities.OfType<ActivatedAbility>().Single(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true);

    /// <summary>Whether the crew cost of <paramref name="vehicle"/> would take <paramref name="creature"/>.</summary>
    private static bool MayCrew(Permanent vehicle, Permanent creature) =>
        CrewOf(vehicle).Costs.OfType<ITapChoiceCost>().Single().EligibleToTap(creature.Controller!).Contains(creature);

    private static Permanent VehicleFor(TestGame game, Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().FirstOrDefault(p => p.Name == Copter)
        ?? On(game, player, Copter);

    private static bool Locked(Permanent host) => host.Abilities.OfType<ActivatedAbility>()
        .Where(a => a is not IManaAbility)
        .All(ActivatedAbilityRestrictions.IsActivatedAbilityRestricted);

    /// <summary>Every clause of line 2 on <paramref name="host"/>, a Devoted Druid.</summary>
    private static void AssertRestricted(TestGame game, Permanent host, bool bound)
    {
        var vehicle = VehicleFor(game, host.Controller!);
        using var scope = game.Game.EnterScope();
        var effects = game.Services.Effects;
        var why = $"{host.Name} is {(bound ? "" : "not ")}bound";
        effects.HasRestriction(host, CombatRestriction.CannotAttack).Should().Be(bound, why);
        effects.HasRestriction(host, CombatRestriction.CannotBlock).Should().Be(bound, why);
        MayCrew(vehicle, host).Should().Be(!bound, why);
        Locked(host).Should().Be(bound, why);
    }

    // ---- X1: cast, at three seats ----

    [Fact]
    [Validates(Gold, 1)]
    [Validates(Gold, 2)]
    public async Task CastOnAnOpponentsCreatureAtThreeSeats_OnlyThatCreatureIsRestricted()
    {
        await PlayRestriction(Variant.ThreeSeats, omitLine: false);
    }

    internal static async Task PlayRestriction(Variant variant, bool omitLine)
    {
        if (!omitLine)
        {
            var games = new BoundInGoldInAGameTests();
            if (variant == Variant.ControlChange)
            {
                await games.AControlChange_OfTheCreatureOrOfTheAura_LeavesTheRestrictions(stealAura: true);
                return;
            }
            if (variant == Variant.Copy)
            {
                await games.ATokenCopyOfTheAura_RestrictsItsOwnCreature_AndKeepsDoingSoWhenTheOriginalLeaves();
                return;
            }
        }

        using var game = Table.New(atLeast: variant == Variant.Plain ? 2 : 3);
        var druid = On(game, game.Bob, Druid);
        var other = On(game, game.Players.Count > 2 ? game.Players[^1] : game.Alice, Druid);

        var aura = await Cast(game, druid);
        if (omitLine) game.Services.Effects.Register(AbilityEffects.LoseAll(aura));

        AssertRestricted(game, druid, bound: true);
        AssertRestricted(game, other, bound: false);
    }

    [Theory]
    [Validates(Gold, 1)]
    [InlineData("Mind Stone")]
    [InlineData("Expedition Map")]
    public async Task CastOnANoncreaturePermanent_ItsActivatedAbilityCannotBeActivated(string name)
    {
        using var game = Table.New();
        var artifact = On(game, game.Bob, name);
        var other = On(game, game.Players.Count > 2 ? game.Players[^1] : game.Alice, name);

        var aura = await Cast(game, artifact);

        using (game.Game.EnterScope())
        {
            Locked(artifact).Should().BeTrue();
            Locked(other).Should().BeFalse();
        }
        game.Leave(aura, ZoneType.Exile);
        using (game.Game.EnterScope()) Locked(artifact).Should().BeFalse();
    }

    [Fact]
    public async Task ItIsOfferedInAThreeSeatGame()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Gold], Battlefield: ["Plains", "Plains", "Plains"]),
            new(Battlefield: ["Grizzly Bears"]), new());
        var aura = table.In(table.Alice, ZoneType.Hand, Gold);
        List<Guid>? offered = null;

        await table.RunAsync(p =>
        {
            if (table.AliceTurn && table.IsMain && p.LegalActions is { } actions)
                offered ??= [.. actions.CastableCardIds];
            return null;
        }, _ => null);

        table.Problems.Should().BeEmpty();
        offered.Should().NotBeNull().And.Contain(aura.InstanceId);
    }

    // ---- C1: CR 508.1c, 509.1b ----

    [Fact]
    [Validates(Gold, 2)]
    public async Task TheEnchantedCreature_CannotBeDeclaredAsAttackerOrBlocker()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Gold], Battlefield: ["Hill Giant", "Plains", "Plains", "Plains"]),
            new(Battlefield: ["Grizzly Bears", "Runeclaw Bear"]), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Gold);
        var giant = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var bears = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var free = table.In(table.Bob, ZoneType.Battlefield, "Runeclaw Bear");
        table.PreferTargets.Add(bears.InstanceId);
        table.Attack.Add(giant.InstanceId);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura)), maxTurns: 3);

        table.Problems.Should().BeEmpty();
        aura.AttachedTo.Should().BeSameAs(bears);
        var blocks = table.Prompts.Single(p => p.PlayerId == table.Bob.Id && p.EligibleBlockerIds is not null);
        blocks.EligibleBlockerIds.Should().NotContain(bears.InstanceId).And.Contain(free.InstanceId);
        var attacks = table.Prompts.Single(p => p.PlayerId == table.Bob.Id && p.EligibleAttackerIds is not null);
        attacks.EligibleAttackerIds.Should().NotContain(bears.InstanceId).And.Contain(free.InstanceId);
    }

    // ---- C2: CR 602.5, 605.1a ----

    [Fact]
    [Validates(Gold, 2)]
    public async Task ItsNonManaAbilityIsNotOfferedAndAForcedActivationIsRejected_ItsManaAbilityWorks()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Gold], Battlefield: [Druid, "Plains", "Plains", "Plains"]), new(), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Gold);
        var druid = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Druid);
        var untap = druid.Abilities.OfType<ActivatedAbility>().First(a => a is not IManaAbility);
        table.PreferTargets.Add(druid.InstanceId);
        // Pay with the Plains, so the Druid is still untapped to tap for {G} afterwards.
        table.ManaAnswer = _ => new ChooseManaCommand(
            table.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Plains").Select(c => c.InstanceId).ToArray());
        bool? offeredBefore = null, offeredAfter = null;
        int? green = null;
        bool Offered() => table.Prompts.Last().LegalActions!.ActivatableAbilities
            .Any(a => a.PermanentInstanceId == druid.InstanceId && a.AbilityId == untap.Id);

        await table.RunAsync(table.InMain(
            () => { offeredBefore = Offered(); return LiveTable.Cast(aura); },
            () => { offeredAfter = Offered(); return new ActivateAbilityCommand(druid.InstanceId, untap.Id); },
            () => new ActivateManaAbilityCommand(druid.InstanceId, "G"),
            () => { green = table.Alice.ManaPool.Green; return null; }));

        table.Problems.Should().ContainSingle().Which.Should().Contain("ActivateAbilityCommand rejected");
        offeredBefore.Should().BeTrue("the control: the ability is offered before the Aura");
        offeredAfter.Should().BeFalse();
        green.Should().Be(1, "mana abilities are not stopped (CR 605.1a)");
        druid.Counters.Count(Majik.Core.Counters.CounterType.MinusOneMinusOne).Should().Be(0, "nothing was paid");
    }

    // ---- C3: CR 602.5, 606 ----

    [Fact]
    [Validates(Gold, 1)]
    [Validates(Gold, 2)]
    public async Task OnAPlaneswalker_ItsLoyaltyAbilitiesCannotBeActivated()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Gold], Battlefield: ["Liliana of the Veil", "Plains", "Plains", "Plains"]), new(), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Gold);
        var liliana = (Planeswalker)table.In(table.Alice, ZoneType.Battlefield, "Liliana of the Veil");
        var plus = liliana.EffectiveAbilities.OfType<LoyaltyAbility>().First();
        var loyalty = liliana.Loyalty;
        table.PreferTargets.Add(liliana.InstanceId);
        int? offeredBefore = null, offeredAfter = null;
        int Offered() => table.Prompts.Last().LegalActions!.ActivatableAbilities
            .Count(a => a.PermanentInstanceId == liliana.InstanceId);

        await table.RunAsync(table.InMain(
            () => { offeredBefore = Offered(); return LiveTable.Cast(aura); },
            () => { offeredAfter = Offered(); return new ActivateLoyaltyAbilityCommand(liliana.InstanceId, plus.Id); }));

        table.Problems.Should().ContainSingle().Which.Should().Contain("ActivateLoyaltyAbilityCommand rejected");
        offeredBefore.Should().BeGreaterThan(0, "the control: loyalty abilities are offered before the Aura");
        offeredAfter.Should().Be(0);
        liliana.Loyalty.Should().Be(loyalty);
    }

    // ---- C4: CR 702.122a, 702.171a ----

    [Fact]
    [Validates(Gold, 2)]
    public async Task TheEnchantedCreature_IsNotAmongTheCreaturesThatCanCrew()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Gold],
                Battlefield: [Copter, "Hill Giant", "Grizzly Bears", "Memnite", "Plains", "Plains", "Plains"]), new(), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Gold);
        var copter = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Copter);
        var giant = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var bears = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var memnite = table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        table.PreferTargets.Add(giant.InstanceId);
        List<Guid>? candidates = null;
        table.ChoiceAnswer = p =>
        {
            if (p.Candidates?.Any(c => c.InstanceId == bears.InstanceId) != true) return null;
            candidates = [.. p.Candidates.Select(c => c.InstanceId)];
            return new ChoiceCommand(p.ChoiceView!.Kind, [bears.InstanceId]);
        };

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(aura),
            () => new ActivateAbilityCommand(copter.InstanceId, CrewOf(copter).Id)));

        table.Problems.Should().BeEmpty();
        candidates.Should().BeEquivalentTo(new[] { bears.InstanceId, memnite.InstanceId });
        bears.IsTapped.Should().BeTrue();
        giant.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Validates(Gold, 2)]
    public async Task WhenTheOtherCreaturesLackPower_CrewIsNotOffered()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Gold],
                Battlefield: ["Heart of Kiran", "Hill Giant", "Grizzly Bears", "Plains", "Plains", "Plains"]), new(), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Gold);
        var heart = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Heart of Kiran");
        var giant = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        table.PreferTargets.Add(giant.InstanceId);
        bool? offeredBefore = null, offeredAfter = null;
        bool Offered() => table.Prompts.Last().LegalActions!.ActivatableAbilities
            .Any(a => a.PermanentInstanceId == heart.InstanceId);

        await table.RunAsync(table.InMain(
            () => { offeredBefore = Offered(); return LiveTable.Cast(aura); },
            () => { offeredAfter = Offered(); return null; }));

        table.Problems.Should().BeEmpty();
        offeredBefore.Should().BeTrue("the control: 5 power pays crew 3");
        offeredAfter.Should().BeFalse("the Bears' 2 power does not pay crew 3");
    }

    // CR 702.171a — saddling is not crewing: the enchanted creature still saddles a Mount.
    [Fact]
    public async Task TheEnchantedCreature_CanStillSaddleAMount()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Gold], Battlefield: ["Quilled Charger", "Hill Giant", "Plains", "Plains", "Plains"]),
            new(), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Gold);
        var mount = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Quilled Charger");
        var giant = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        table.PreferTargets.Add(giant.InstanceId);
        var saddle = mount.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Label?.StartsWith("Saddle ", StringComparison.Ordinal) == true);
        bool? saddled = null;

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(aura),
            () => new ActivateAbilityCommand(mount.InstanceId, saddle.Id),
            () => { saddled = CrewAndSaddle.IsSaddled(mount); return null; }));

        table.Problems.Should().BeEmpty();
        aura.AttachedTo.Should().BeSameAs(giant);
        saddled.Should().BeTrue();
        giant.IsTapped.Should().BeTrue();
    }

    // CR 601.2h, 602.2b — the cost is paid as the ability is activated; an Aura that arrives afterwards
    // does not unpay it. Regression guard.
    [Fact]
    public async Task ArrivingAfterCrewWasActivated_TheVehicleStillBecomesACreature()
    {
        using var game = ThreeSeats();
        var copter = On(game, game.Bob, Copter);
        var bears = On(game, game.Bob, "Grizzly Bears");
        (await game.ActivateAsync(game.Bob, CrewOf(copter))).Should().BeTrue();
        bears.IsTapped.Should().BeTrue();

        var aura = (Permanent)game.Enter(game.Alice, Gold);
        aura.AttachTo(bears);
        await game.ResolveAsync();

        copter.IsEffectivelyCreature().Should().BeTrue();
    }

    // CR 602.5 — on a Vehicle that is not a creature, the lock takes its crew ability.
    [Fact]
    [Validates(Gold, 1)]
    public async Task OnAVehicle_ItsCrewAbilityCannotBeActivated()
    {
        using var game = ThreeSeats();
        var copter = On(game, game.Bob, Copter);
        var bears = On(game, game.Bob, "Grizzly Bears");

        var aura = await Cast(game, copter);

        (await game.ActivateAsync(game.Bob, CrewOf(copter))).Should().BeFalse();
        bears.IsTapped.Should().BeFalse();
        game.Leave(aura, ZoneType.Exile);
        (await game.ActivateAsync(game.Bob, CrewOf(copter))).Should().BeTrue();
    }

    // ---- X2, X3: leaving and returning (CR 400.7) ----

    [Fact]
    public async Task TheAuraBounced_ItsEffectEnds_AndCastAgainItRestrictsOnlyTheSecondCreature()
    {
        using var game = ThreeSeats();
        var first = On(game, game.Bob, Druid);
        var second = On(game, game.Carol, Druid);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, first);

        game.Leave(aura, ZoneType.Hand);
        AssertRestricted(game, first, bound: false);
        game.Services.Effects.EffectCount.Should().Be(effects);

        game.AddMana(game.Alice, "WWW");
        (await game.CastAsync(game.Alice, aura, second)).Should().BeTrue();
        await game.ResolveAsync();

        AssertRestricted(game, second, bound: true);
        AssertRestricted(game, first, bound: false);
    }

    [Fact]
    public async Task TheEnchantedCreatureLeavesAndReturns_TheAuraDiesAndTheNewObjectIsFree()
    {
        using var game = ThreeSeats();
        var druid = On(game, game.Bob, Druid);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, druid);

        game.Leave(druid, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(druid, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        game.CheckStateBasedActions();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        AssertRestricted(game, druid, bound: false);
        game.Services.Effects.EffectCount.Should().Be(effects);
    }

    // ---- X4: no longer a legal object (CR 704.5m, 702.16c) ----

    [Fact]
    public async Task TheEnchantedCreatureGainsProtectionFromWhite_TheAuraFallsOffAndItsEffectEnds()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Gold], Battlefield: ["Plains", "Plains", "Plains"]),
            new(Battlefield: ["Giver of Runes", "Grizzly Bears"]), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Gold);
        var giver = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Giver of Runes");
        var bears = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var protect = giver.Abilities.OfType<ActivatedAbility>().Single();
        table.PreferTargets.Add(bears.InstanceId);
        table.ChoiceAnswer = p => p.ChoiceOptions?.FirstOrDefault(o => o.Label == "White") is { } white
            ? new ChoiceCommand(p.ChoiceView!.Kind, [white.Id])
            : null;
        var activated = false;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura)), p =>
        {
            if (activated || aura.AttachedTo != bears || table.StackCount != 0) return null;
            activated = true;
            return new ActivateAbilityCommand(giver.InstanceId, protect.Id);
        });

        table.Problems.Should().BeEmpty();
        activated.Should().BeTrue();
        aura.Zone.Should().Be(ZoneType.Graveyard);
        using var scope = table.Facade.Game.EnterScope();
        table.Facade.ContinuousEffects.HasRestriction(bears, CombatRestriction.CannotAttack).Should().BeFalse();
    }

    // ---- X5, X6: control changes (CR 109.5) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AControlChange_OfTheCreatureOrOfTheAura_LeavesTheRestrictions(bool stealAura)
    {
        using var game = ThreeSeats();
        var druid = On(game, game.Bob, Druid);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, druid);
        var registered = game.Services.Effects.EffectCount;

        (stealAura ? aura : druid).ChangeController(game.Carol);
        game.CheckStateBasedActions();

        aura.AttachedTo.Should().BeSameAs(druid);
        AssertRestricted(game, druid, bound: true);
        game.Services.Effects.EffectCount.Should().Be(registered);
        game.Leave(aura, ZoneType.Exile);
        AssertRestricted(game, druid, bound: false);
        game.Services.Effects.EffectCount.Should().Be(effects);
    }

    // ---- X7, X8: copies (CR 707) ----

    [Fact]
    public async Task ATokenCopyOfTheEnchantedCreature_IsNotRestricted()
    {
        using var game = ThreeSeats();
        var druid = On(game, game.Bob, Druid);
        await Cast(game, druid);

        var token = await CopyToken(game, druid);

        AssertRestricted(game, token, bound: false);
        AssertRestricted(game, druid, bound: true);
    }

    [Fact]
    public async Task ATokenCopyOfTheAura_RestrictsItsOwnCreature_AndKeepsDoingSoWhenTheOriginalLeaves()
    {
        using var game = ThreeSeats();
        var first = On(game, game.Bob, Druid);
        var second = On(game, game.Carol, Druid);
        var original = await Cast(game, first);
        game.Script(game.Alice).QueueFromPile(second);

        var copy = await CopyToken(game, original);

        copy.AttachedTo.Should().BeSameAs(second);
        AssertRestricted(game, first, bound: true);
        AssertRestricted(game, second, bound: true);
        game.Leave(original, ZoneType.Exile);
        AssertRestricted(game, first, bound: false);
        AssertRestricted(game, second, bound: true);
        game.Leave(copy, ZoneType.Exile);
        AssertRestricted(game, second, bound: false);
    }

    // ---- X9, C5: a fork of the game ----

    [Fact]
    public async Task InAFork_TheCombatAndCrewRestrictionsFollowTheForksAura()
    {
        using var game = ThreeSeats();
        var druid = On(game, game.Bob, Druid);
        var vehicle = On(game, game.Bob, Copter);
        var aura = await Cast(game, druid);

        var fork = GameStateCloner.Clone(game.Game.Players);
        var forkGame = fork.Players[0].Game!;
        var forkAura = (Permanent)fork.CardMap[aura.InstanceId];
        var forkDruid = (Permanent)fork.CardMap[druid.InstanceId];
        var forkVehicle = (Permanent)fork.CardMap[vehicle.InstanceId];
        using (forkGame.EnterScope())
        {
            AssertForked(bound: true);
            forkGame.Services.Zones.MoveCard(forkAura, ZoneType.Battlefield, ZoneType.Graveyard);
            AssertForked(bound: false);
        }
        AssertRestricted(game, druid, bound: true);
        aura.AttachedTo.Should().BeSameAs(druid);

        void AssertForked(bool bound)
        {
            forkGame.Services.Effects.HasRestriction(forkDruid, CombatRestriction.CannotAttack).Should().Be(bound);
            forkGame.Services.Effects.HasRestriction(forkDruid, CombatRestriction.CannotBlock).Should().Be(bound);
            MayCrew(forkVehicle, forkDruid).Should().Be(!bound);
        }
    }

    [Fact]
    public async Task InAFork_TheActivationLockFollowsTheForksAura()
    {
        using var game = ThreeSeats();
        var druid = On(game, game.Bob, Druid);
        var aura = await Cast(game, druid);

        var fork = GameStateCloner.Clone(game.Game.Players);
        var forkGame = fork.Players[0].Game!;
        var forkAura = (Permanent)fork.CardMap[aura.InstanceId];
        var forkDruid = (Permanent)fork.CardMap[druid.InstanceId];
        using var scope = forkGame.EnterScope();
        Locked(forkDruid).Should().BeTrue();
        forkGame.Services.Zones.MoveCard(forkAura, ZoneType.Battlefield, ZoneType.Graveyard);
        Locked(forkDruid).Should().BeFalse();
    }

    // ---- X10: a player leaves (CR 800.4a) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayerConcedesAtThreeSeats_TheAuraAndItsEffectsAreGone(bool hostOwnerLeaves)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Gold], Battlefield: ["Plains", "Plains", "Plains"]),
            new(Battlefield: [Druid]), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Gold);
        var druid = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Druid);
        table.PreferTargets.Add(druid.InstanceId);
        var before = table.Facade.ContinuousEffects.EffectCount;
        var cast = false;
        var conceded = false;
        int? effectsAttached = null;

        await table.RunAsync(prompt =>
        {
            if (conceded || !table.IsMain || table.StackCount != 0) return null;
            if (!cast && table.AliceTurn) { cast = true; return LiveTable.Cast(aura); }
            if (aura.AttachedTo == druid)
            {
                effectsAttached = table.Facade.ContinuousEffects.EffectCount;
                conceded = true;
                _ = table.Facade.ConcedeAsync(hostOwnerLeaves ? table.Bob.Id : table.Alice.Id);
            }
            return null;
        }, _ => null, maxTurns: 2);

        // The departure retires the open priority prompt, so the harness's pass to it is refused (CR 800.4).
        table.Problems.Where(p => !p.Contains("no pending prompt", StringComparison.Ordinal)).Should().BeEmpty();
        conceded.Should().BeTrue();
        effectsAttached.Should().BeGreaterThan(before);
        table.Facade.ContinuousEffects.EffectCount.Should().Be(before);
        if (hostOwnerLeaves)
        {
            aura.Zone.Should().Be(ZoneType.Graveyard);
        }
        else
        {
            table.Alice.Zones.Battlefield.GetCards().Should().NotContain(aura);
            using var scope = table.Facade.Game.EnterScope();
            table.Facade.ContinuousEffects.HasRestriction(druid, CombatRestriction.CannotAttack).Should().BeFalse();
            Locked(druid).Should().BeFalse();
        }
    }

    // ---- X11: one board wipe ----

    [Fact]
    public async Task ABoardWipeOfTwoHosts_PutsBothAurasInTheGraveyardAndLeavesNoEffect()
    {
        using var game = ThreeSeats();
        var first = On(game, game.Bob, Druid);
        var second = On(game, game.Carol, "Mind Stone");
        var effects = game.Services.Effects.EffectCount;
        var auras = new[] { await Cast(game, first), await Cast(game, second) };
        var moves = game.Record<CardMovedEvent>();

        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            foreach (var host in new[] { first, second })
                game.Services.Zones.MoveCard(host, ZoneType.Battlefield, ZoneType.Graveyard);
        }
        game.CheckStateBasedActions();

        foreach (var aura in auras)
        {
            aura.Zone.Should().Be(ZoneType.Graveyard);
            moves.Should().ContainSingle(m => m.Card == aura);
        }
        game.Services.Effects.EffectCount.Should().Be(effects);
    }

    // ---- save and replay ----

    [Fact]
    public async Task ARestoredGame_HasTheRestrictions()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: [Gold], Battlefield: ["Plains", "Plains", "Plains"]),
            new(Battlefield: [Druid, Copter]), new());
        var table = Position();
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Gold);
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, Druid).InstanceId);
        GameSnapshot? saved = null;

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(aura),
            () => { saved = table.Facade.SaveSnapshot(); return null; }));

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        var replay = Position();
        var restoredAura = (Permanent)replay.In(replay.Alice, ZoneType.Hand, Gold);
        using var restored = await GameFacade.FromSnapshot(saved!, () => replay.Facade,
            onFacadeCreated: facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto next;
        do { next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (next.LegalActions is null);

        var druid = (Permanent)replay.In(restored.Bob, ZoneType.Battlefield, Druid);
        var copter = (Permanent)replay.In(restored.Bob, ZoneType.Battlefield, Copter);
        restoredAura.AttachedTo.Should().BeSameAs(druid);
        using var scope = restored.Game.EnterScope();
        restored.ContinuousEffects.HasRestriction(druid, CombatRestriction.CannotAttack).Should().BeTrue();
        restored.ContinuousEffects.HasRestriction(druid, CombatRestriction.CannotBlock).Should().BeTrue();
        MayCrew(copter, druid).Should().BeFalse();
        Locked(druid).Should().BeTrue();
    }

    // ---- performance bound: registrations grow linearly ----

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void RegistrationsScaleWithTheNumberOfAuras(int copies)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Grizzly Bears");
        var auras = Enumerable.Range(0, copies).Select(_ => game.Place(game.Alice, Gold, ZoneType.Hand)).ToArray();
        var services = game.Services;
        var effects = services.Effects.EffectCount;
        var handlers = ((EventBus)services.EventBus).HandlerCount;

        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        services.Effects.EffectCount.Should().Be(effects + 4 * copies, "each Aura forbids attacking, blocking, crewing and nonmana activations");

        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Exile);
        services.Effects.EffectCount.Should().Be(effects);
        ((EventBus)services.EventBus).HandlerCount.Should().Be(handlers);
    }
}
