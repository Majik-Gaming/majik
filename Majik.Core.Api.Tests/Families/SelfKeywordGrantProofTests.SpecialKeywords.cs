using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SelfKeywordGrantProofTests
{
    private const string Keeper = "Keeper of Kookus";
    private const string RedProtection = SelfKeywordGrantFamily.RedProtection;

    [Theory]
    [InlineData("Glimmering Angel", "Shroud", false, true)]
    [InlineData("Glimmering Angel", "Shroud", true, true)]
    [InlineData("Horror of the Dim", "Hexproof", false, true)]
    [InlineData("Horror of the Dim", "Hexproof", true, false)]
    public async Task ANewGrantRechecksAnExistingSpellTargetAndKeepsAnAttachedAura(
        string name, string keyword, bool ownSpell, bool illegal)
    {
        using var game = Table.New(Variant.ThreeSeats);
        var source = (Permanent)game.Place(game.Alice, name);
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Pacifism", "1W", source);
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(source);
        var before = source.GetEffectivePower();
        var caster = ownSpell ? game.Alice : game.Bob;
        await ScenarioKit.Cast(game, caster, "Giant Growth", "G", source);
        await Activate(game, game.Alice, source, Reading(name, keyword));
        CombatAbilities.HasKeyword(source, keyword).Should().BeFalse();
        game.Services.Stack.Count.Should().Be(2);
        await game.ResolveAsync();

        CombatAbilities.HasKeyword(source, keyword).Should().BeTrue();
        source.GetEffectivePower().Should().Be(before + (illegal ? 0 : 3), "CR 608.2b checks targets again");
        aura.AttachedTo.Should().BeSameAs(source, "CR 115.1b only the Aura spell targets");
        game.Carol.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData("Glimmering Angel", "Shroud", false, 0)]
    [InlineData("Glimmering Angel", "Shroud", true, 0)]
    [InlineData("Horror of the Dim", "Hexproof", false, 0)]
    [InlineData("Horror of the Dim", "Hexproof", true, 1)]
    public async Task ANewGrantAlsoRechecksAnActivatedAbilityTarget(string name, string keyword, bool ownAbility, int damage)
    {
        using var game = Table.New(Variant.ThreeSeats);
        var source = (Permanent)game.Place(game.Alice, name);
        var controller = ownAbility ? game.Alice : game.Bob;
        var pinger = (Permanent)game.Place(controller, "Walking Ballista");
        pinger.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var ping = pinger.Abilities.OfType<ActivatedAbility>().Should().ContainSingle(ability => ability.TargetRequests.Count > 0).Which;
        (await game.ActivateAsync(controller, ping, source)).Should().BeTrue();
        await Activate(game, game.Alice, source, Reading(name, keyword));
        game.Services.Stack.Count.Should().Be(2);
        await game.ResolveAsync();

        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeTrue();
        source.MarkedDamage.Should().Be(damage, "CR 608.2b also rechecks the targets of abilities");
        pinger.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1, "an illegal target at resolution does not refund the cost");
    }

    [Theory]
    [InlineData("Lightning Bolt", true)]
    [InlineData("Murder", false)]
    public async Task RedProtectionMakesAnExistingRedTargetIllegalWithANonredControl(string spell, bool survives)
    {
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, Keeper);
        await ScenarioKit.Cast(game, game.Bob, spell, survives ? "R" : "1BB", source);
        await Activate(game, game.Alice, source, Reading(Keeper, RedProtection));
        SelfKeywordGrantProof.HasGrant(source, RedProtection).Should().BeFalse();
        await game.ResolveAsync();

        source.Zone.Should().Be(survives ? ZoneType.Battlefield : ZoneType.Graveyard, "CR 702.16b and 608.2b");
        game.Services.Stack.Count.Should().Be(0);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#6221")]
    public async Task RedProtectionAlsoPreventsTheCreaturesOwnDamage()
    {
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, Keeper);
        await ScenarioKit.Cast(game, game.Alice, "Kiku's Shadow", "BB", source);
        await Activate(game, game.Alice, source, Reading(Keeper, RedProtection));
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Battlefield, "the red creature deals the damage (CR 120.7, 702.16e)");
        source.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public async Task RedProtectionPreventsUntargetedDamageAndShedsOnlyAnIllegalAttachment()
    {
        using var game = Table.New(Variant.ThreeSeats, deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Keeper);
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var whiteAura = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Pacifism", "1W", source);
        await game.ResolveAsync();
        var redAura = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Pacifism", "1W", source);
        await game.ResolveAsync();
        game.Services.Effects.Register(ColorEffects.BecomesColors(redAura, [ManaColor.Red]));
        redAura.AttachedTo.Should().BeSameAs(source);
        whiteAura.AttachedTo.Should().BeSameAs(source);
        await ScenarioKit.Cast(game, game.Alice, "Pyroclasm", "1R");
        await Activate(game, game.Alice, source, Reading(Keeper, RedProtection));
        game.Services.Stack.Count.Should().Be(2);
        await game.ResolveAsync();

        SelfKeywordGrantProof.HasGrant(source, RedProtection).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.MarkedDamage.Should().Be(0, "CR 702.16e prevents damage even when it does not target");
        other.Zone.Should().Be(ZoneType.Graveyard);
        redAura.Zone.Should().Be(ZoneType.Graveyard, "CR 702.16c and 704.5m");
        whiteAura.AttachedTo.Should().BeSameAs(source);
        await game.PlayOnAsync(game.Alice, 1, 1);
        SelfKeywordGrantProof.HasGrant(source, RedProtection).Should().BeFalse("CR 514.2");
    }

    [Fact]
    public async Task ARedEquipmentUnattachesAndRemainsOnTheBattlefield()
    {
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, Keeper);
        var equipment = (Permanent)game.Place(game.Alice, "Bonesplitter");
        var equip = equipment.Abilities.OfType<EquipActivatedAbility>().Should().ContainSingle().Which;
        game.AddMana(game.Alice, "C");
        (await game.ActivateAsync(game.Alice, equip, source)).Should().BeTrue();
        await game.ResolveAsync();
        equipment.AttachedTo.Should().BeSameAs(source);
        game.Services.Effects.Register(ColorEffects.BecomesColors(equipment, [ManaColor.Red]));
        await Activate(game, game.Alice, source, Reading(Keeper, RedProtection));
        await game.ResolveAsync();

        SelfKeywordGrantProof.HasGrant(source, RedProtection).Should().BeTrue();
        equipment.AttachedTo.Should().BeNull("CR 702.16d and 704.5n");
        equipment.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task IndestructibleAnswersDestroyAndLethalDamageButNotZeroToughness()
    {
        using var game = Table.New(Variant.ThreeSeats, deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, "Wily Bandar");
        var reading = Reading(source.Name, "Indestructible");
        var reference = source.Ref;
        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", source);
        await Activate(game, game.Alice, source, reading);
        CombatAbilities.HasIndestructible(source).Should().BeFalse();
        await game.ResolveAsync();
        CombatAbilities.HasIndestructible(source).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Carol, "Lightning Bolt", "R", source);
        await game.ResolveAsync();
        source.Ref.Should().Be(reference);
        source.Zone.Should().Be(ZoneType.Battlefield, "CR 702.12b and 704.5g");
        source.MarkedDamage.Should().Be(3);

        await game.PlayOnAsync(game.Alice, 1, 1);
        source.Ref.Should().Be(reference);
        CombatAbilities.HasIndestructible(source).Should().BeFalse();
        source.MarkedDamage.Should().Be(0, "CR 514.2 expires the grant as it removes damage");

        await Activate(game, game.Alice, source, reading);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Bob, "Disfigure", "B", source);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Graveyard, "CR 704.5f puts a creature with zero toughness into the graveyard");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task InfectChangesOnlyTheDamageThatOccursWhileItApplies(bool beforeDamage, bool blocked)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Vector Asp", "Swamp"]),
            new Seat(Battlefield: ["Wall of Stone"]), new Seat());
        using var facade = table.Facade;
        var asp = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Vector Asp");
        var wall = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Wall of Stone");
        table.Attack.Add(asp.InstanceId);
        if (blocked) table.Blocks.Add((wall.InstanceId, asp.InstanceId));
        var grant = table.InStep(beforeDamage ? StepStateType.DeclareBlockers : StepStateType.CombatDamage,
            () => new ActivateAbilityCommand(asp.InstanceId, Ability(asp, Reading(asp.Name, "Infect")).Id));
        var seen = new List<bool>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (hit.Source == asp) seen.Add(CombatAbilities.HasInfect(asp));
        });
        var beforeCleanup = false;
        var end = table.InStep(StepStateType.End, () =>
        {
            beforeCleanup = true;
            CombatAbilities.HasInfect(asp).Should().BeTrue();
            wall.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(beforeDamage && blocked ? 1 : 0);
            wall.MarkedDamage.Should().Be(!beforeDamage && blocked ? 1 : 0);
            return null;
        });
        CombatAbilities.HasInfect(asp).Should().BeFalse();
        await table.RunAsync(prompt => grant(prompt) ?? end(prompt));

        table.Problems.Should().BeEmpty();
        beforeCleanup.Should().BeTrue();
        seen.Should().Equal(beforeDamage);
        table.Bob.PoisonCounters.Should().Be(beforeDamage && !blocked ? 1 : 0);
        table.Bob.LifeTotal.Should().Be(!beforeDamage && !blocked ? 19 : 20);
        table.Carol.PoisonCounters.Should().Be(0);
        CombatAbilities.HasInfect(asp).Should().BeFalse();
    }

    [Theory]
    [InlineData("Grizzly Bears", true, false)]
    [InlineData("Grizzly Bears", false, true)]
    [InlineData("Soltari Foot Soldier", true, true)]
    public async Task ShadowGainedByTheBlockerCanChangeWhichAttackerItMayBlock(string attackerName, bool early, bool blocked)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [attackerName]),
            new Seat(Battlefield: ["Soltari Emissary", "Plains"]));
        using var facade = table.Facade;
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, attackerName);
        var blocker = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Soltari Emissary");
        var damage = attacker.GetEffectivePower();
        table.Attack.Add(attacker.InstanceId);
        if (blocked) table.Blocks.Add((blocker.InstanceId, attacker.InstanceId));
        var grant = table.InStep(early ? StepStateType.DeclareAttackers : StepStateType.DeclareBlockers,
            () => new ActivateAbilityCommand(blocker.InstanceId, Ability(blocker, Reading(blocker.Name, "Shadow")).Id));
        var atDamage = new List<bool>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (hit.Source == attacker) atDamage.Add(CombatAbilities.HasShadow(blocker));
        });

        CombatAbilities.HasShadow(blocker).Should().BeFalse();
        await table.RunAsync(_ => null, grant);
        table.Problems.Should().BeEmpty();
        atDamage.Should().Equal(true);
        table.Bob.LifeTotal.Should().Be(blocked ? 20 : 20 - damage);
    }

    // Check the defender's actual block offer and whether the established block survives the grant (CR 509.1h).
    [Theory]
    [InlineData("Soltari Emissary", "Shadow", "Plains", "Grizzly Bears", null, null, true, false)]
    [InlineData("Soltari Emissary", "Shadow", "Plains", "Grizzly Bears", null, null, false, true)]
    [InlineData("Soltari Emissary", "Shadow", "Plains", "Dauthi Horror", null, null, true, true)]
    [InlineData("Hooded Kavu", "Fear", "Swamp", "Grizzly Bears", null, null, true, false)]
    [InlineData("Hooded Kavu", "Fear", "Swamp", "Grizzly Bears", null, null, false, true)]
    [InlineData("Hooded Kavu", "Fear", "Swamp", "Memnite", null, null, true, true)]
    [InlineData("Hooded Kavu", "Fear", "Swamp", "Walking Corpse", null, null, true, true)]
    [InlineData("Deeptread Merrow", "Islandwalk", "Island", "Wall of Stone", "Island", null, true, false)]
    [InlineData("Deeptread Merrow", "Islandwalk", "Island", "Wall of Stone", "Island", null, false, true)]
    [InlineData("Deeptread Merrow", "Islandwalk", "Island", "Wall of Stone", null, "Island", true, true)]
    [InlineData("River Merfolk", "Mountainwalk", "Island", "Wall of Stone", "Mountain", null, true, false)]
    [InlineData("River Merfolk", "Mountainwalk", "Island", "Wall of Stone", "Mountain", null, false, true)]
    [InlineData("River Merfolk", "Mountainwalk", "Island", "Wall of Stone", "Darksteel Citadel", "Blood Moon", true, false)]
    [InlineData(Keeper, RedProtection, "Mountain", "Hill Giant", null, null, true, false)]
    [InlineData(Keeper, RedProtection, "Mountain", "Hill Giant", null, null, false, true)]
    [InlineData(Keeper, RedProtection, "Mountain", "Wall of Blossoms", null, null, true, true)]
    public async Task TheGrantAffectsBlockOffersOnlyBeforeDeclaration(
        string name, string keyword, string mana, string blockerName, string? defendersLand, string? thirdSeatCard,
        bool early, bool canBlock)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [name, mana]),
            new Seat(Battlefield: defendersLand is null ? [blockerName] : [blockerName, defendersLand]),
            new Seat(Battlefield: thirdSeatCard is null ? [] : [thirdSeatCard]));
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        var blocker = table.In(table.Bob, ZoneType.Battlefield, blockerName);
        var power = source.GetEffectivePower();
        table.Attack.Add(source.InstanceId);
        if (canBlock) table.Blocks.Add((blocker.InstanceId, source.InstanceId));
        var seen = new List<(bool Granted, bool Blocked)>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (hit.Source == source)
                seen.Add((SelfKeywordGrantProof.HasGrant(source, keyword), hit.TargetCard == blocker));
        });
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
        await table.RunAsync(table.InStep(early ? StepStateType.DeclareAttackers : StepStateType.DeclareBlockers,
            () => new ActivateAbilityCommand(source.InstanceId, Ability(source, Reading(name, keyword)).Id)));

        table.Problems.Should().BeEmpty();
        table.Prompts.Where(p => p.PlayerId == table.Bob.Id && p.BlockOptions is not null)
            .Any(p => p.BlockOptions!.Any(option => option.BlockerId == blocker.InstanceId
                && option.AttackerIds.Contains(source.InstanceId))).Should().Be(canBlock);
        seen.Should().Equal((true, canBlock));
        table.Bob.LifeTotal.Should().Be(canBlock ? 20 : 20 - power);
        table.Carol.LifeTotal.Should().Be(20);
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
    }
}
