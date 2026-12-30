using Majik.Core.Api.Tests.DeckValidation;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4131 review B2/B3 — a land ability whose printed target names a
/// restriction offers only objects that meet it, in a real game with the
/// deck-built card (CR 115.1). A request that gathers its own candidates is
/// authoritative: when it gathers nothing, nothing can be targeted, rather
/// than any object the description's category names.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class LandTargetRestrictionsInAGameTests
{
    private static ActivatedAbility Ability(ICard card, string effectWords) =>
        card.Abilities.OfType<ActivatedAbility>()
            .First(a => a.Effects.Any(e => (e.Description ?? "").Contains(effectWords, StringComparison.OrdinalIgnoreCase)));

    [Fact]
    public async Task Quicksand_CannotTargetACreatureThatIsNotAttacking()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Quicksand"]), new Seat(Battlefield: ["Savannah Lions"]));
        var quicksand = t.In(t.Alice, ZoneType.Battlefield, "Quicksand");
        var lions = t.In(t.Bob, ZoneType.Battlefield, "Savannah Lions");
        var ability = Ability(quicksand, "attacking");
        t.PreferTargets.Add(lions.InstanceId);
        var offered = false;
        await t.RunAsync(p =>
        {
            if (offered || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            if (p.LegalActions?.ActivatableAbilities.Any(a => a.AbilityId == ability.Id) != true) return null;
            offered = true;
            return new ActivateAbilityCommand(quicksand.InstanceId, ability.Id);
        });
        lions.Zone.Should().Be(ZoneType.Battlefield, "Savannah Lions is not attacking, so it is not a legal target");
        quicksand.Zone.Should().Be(ZoneType.Battlefield, "an ability with no legal target is not activated (CR 602.2b)");
    }

    [Fact]
    [Validates("Quicksand", 2)]
    public async Task Quicksand_GivesAnAttackingCreatureWithoutFlyingMinusOneMinusTwo()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Quicksand"]), new Seat(Battlefield: ["Savannah Lions"]));
        var quicksand = t.In(t.Alice, ZoneType.Battlefield, "Quicksand");
        var lions = t.In(t.Bob, ZoneType.Battlefield, "Savannah Lions");
        var ability = Ability(quicksand, "attacking");
        t.BobAttacks.Add((lions.InstanceId, () => t.Alice.Id));
        t.PreferTargets.Add(lions.InstanceId);
        var sent = false;
        await t.RunAsync(p =>
        {
            if (sent || t.AliceTurn || t.Facade.CurrentPhase != StepStateType.DeclareAttackers || t.StackCount > 0) return null;
            if (p.LegalActions?.ActivatableAbilities.Any(a => a.AbilityId == ability.Id) != true) return null;
            sent = true;
            return new ActivateAbilityCommand(quicksand.InstanceId, ability.Id);
        }, maxTurns: 2);
        t.Problems.Should().BeEmpty();
        sent.Should().BeTrue("Quicksand is offered in the declare attackers step once Savannah Lions attacks (CR 508.1k)");
        quicksand.Zone.Should().Be(ZoneType.Graveyard, "it sacrifices itself");
        lions.Zone.Should().Be(ZoneType.Graveyard, "a 2/1 that gets -1/-2 dies (CR 704.5f)");
        t.Alice.LifeTotal.Should().Be(20);
    }

    /// <summary>"Without flying" (CR 702.9a): an attacking flier is no legal target.</summary>
    [Fact]
    public async Task Quicksand_CannotTargetAnAttackingCreatureWithFlying()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Quicksand"]), new Seat(Battlefield: ["Wind Drake"]));
        var quicksand = t.In(t.Alice, ZoneType.Battlefield, "Quicksand");
        var drake = t.In(t.Bob, ZoneType.Battlefield, "Wind Drake");
        var ability = Ability(quicksand, "attacking");
        t.BobAttacks.Add((drake.InstanceId, () => t.Alice.Id));
        var looked = false;
        var offered = false;
        await t.RunAsync(p =>
        {
            if (t.AliceTurn || t.Facade.CurrentPhase != StepStateType.DeclareAttackers || t.StackCount > 0) return null;
            looked = true;
            offered |= p.LegalActions?.ActivatableAbilities.Any(a => a.AbilityId == ability.Id) == true;
            return null;
        }, maxTurns: 2);
        t.Problems.Should().BeEmpty();
        looked.Should().BeTrue("Alice had priority with Wind Drake attacking");
        offered.Should().BeFalse("an ability with no legal target is not offered (CR 602.2b)");
        quicksand.Zone.Should().Be(ZoneType.Battlefield);
        t.Alice.LifeTotal.Should().Be(18);
    }

    /// <summary>Of an attacker without flying, one with it and a creature that stays home, only the first is a
    /// target; the change ends with the turn (CR 514.2).</summary>
    [Fact]
    public async Task Quicksand_ShrinksTheAttackerWithoutFlying_UntilEndOfTurn()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Quicksand"]),
            new Seat(Battlefield: ["Wind Drake", "Centaur Courser", "Savannah Lions"]));
        var quicksand = t.In(t.Alice, ZoneType.Battlefield, "Quicksand");
        var drake = (Creature)t.In(t.Bob, ZoneType.Battlefield, "Wind Drake");
        var courser = (Creature)t.In(t.Bob, ZoneType.Battlefield, "Centaur Courser");
        var lions = (Creature)t.In(t.Bob, ZoneType.Battlefield, "Savannah Lions");
        var ability = Ability(quicksand, "attacking");
        t.BobAttacks.Add((drake.InstanceId, () => t.Alice.Id));
        t.BobAttacks.Add((courser.InstanceId, () => t.Alice.Id));
        t.PreferTargets.AddRange([drake.InstanceId, lions.InstanceId]);
        var sent = false;
        (int, int)? shrunk = null;
        await t.RunAsync(p =>
        {
            if (sent && t.StackCount == 0 && quicksand.Zone == ZoneType.Graveyard && t.Facade.CurrentPhase == StepStateType.DeclareAttackers)
                shrunk ??= (courser.Power, courser.Toughness);
            if (sent || t.AliceTurn || t.Facade.CurrentPhase != StepStateType.DeclareAttackers || t.StackCount > 0) return null;
            if (p.LegalActions?.ActivatableAbilities.Any(a => a.AbilityId == ability.Id) != true) return null;
            sent = true;
            return new ActivateAbilityCommand(quicksand.InstanceId, ability.Id);
        }, maxTurns: 2);
        t.Problems.Should().BeEmpty();
        shrunk.Should().Be((2, 1), "only Centaur Courser is an attacking creature without flying");
        (courser.Power, courser.Toughness).Should().Be((3, 3), "the change ends in cleanup");
        (drake.Power, drake.Toughness).Should().Be((2, 2));
        (lions.Power, lions.Toughness).Should().Be((2, 1));
        t.Alice.LifeTotal.Should().Be(16, "Courser dealt 2 and Drake 2");
    }

    [Fact]
    public async Task BlinkmothNexus_PumpsOnlyABlinkmoth()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Blinkmoth Nexus", "Memnite", "Wastes", "Wastes", "Wastes"]), new Seat());
        var nexus = t.In(t.Alice, ZoneType.Battlefield, "Blinkmoth Nexus");
        var memnite = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Memnite");
        var animate = Ability(nexus, "become");
        var pump = Ability(nexus, "+1/+1");
        t.PreferTargets.Add(memnite.InstanceId);
        var wastes = t.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Wastes").Select(c => c.InstanceId).ToArray();
        t.ManaAnswer = _ => new ChooseManaCommand(wastes);
        var stage = 0;
        (int, int)? nexusPt = null;
        (int, int)? memnitePt = null;
        var pumpOffered = false;
        var nexusTapped = false;
        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            switch (stage)
            {
                case 0:
                    stage = 1;
                    return new ActivateAbilityCommand(nexus.InstanceId, animate.Id);
                case 1:
                    stage = 2;
                    pumpOffered = p.LegalActions?.ActivatableAbilities.Any(a => a.AbilityId == pump.Id) == true;
                    nexusTapped = ((Permanent)nexus).IsTapped;
                    return new ActivateAbilityCommand(nexus.InstanceId, pump.Id);
                case 2:
                    stage = 3;
                    var n = (Majik.Core.Effects.CreatureCharacteristics)t.Facade.ContinuousEffects.Compute((Permanent)nexus);
                    var m = (Majik.Core.Effects.CreatureCharacteristics)t.Facade.ContinuousEffects.Compute(memnite);
                    nexusPt = (n.Power, n.Toughness);
                    memnitePt = (m.Power, m.Toughness);
                    return null;
            }
            return null;
        });
        t.Problems.Should().BeEmpty();
        nexusTapped.Should().BeFalse("the animation is paid by a Wastes, leaving the Nexus to tap for its pump");
        pumpOffered.Should().BeTrue("the animated Nexus is a Blinkmoth creature to target");
        memnitePt.Should().Be((1, 1), "Memnite is not a Blinkmoth, so it is not a legal target");
        nexusPt.Should().Be((2, 2), "the only Blinkmoth, the animated Nexus, gets +1/+1");
    }
}
