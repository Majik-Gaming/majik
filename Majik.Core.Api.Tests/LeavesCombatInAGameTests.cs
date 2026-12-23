using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 506.4 — an attacking or blocking permanent that stops being a creature is removed from
/// combat and does not come back when it is a creature again; what it was blocking stays
/// blocked (CR 509.1h).
/// </summary>
[WholeCards.OwnCardRows("what happens to an attacker or blocker whose creature type is taken away (CR 506.4), not what the cards print")]
public sealed class LeavesCombatInAGameTests
{
    // Heart of Kiran enchanted by Ensoul Artifact attacks uncrewed; Disenchant takes the Aura.
    private const string Vehicle = "Heart of Kiran";
    private const string Aura = "Tezzeret's Touch";
    private const string ArtifactLand = "Darksteel Citadel";

    private static Permanent On(LiveTable t, Player p, string name) => (Permanent)t.In(p, ZoneType.Battlefield, name);

    private static ActivateAbilityCommand? Crew(PromptDto prompt, Permanent vehicle) =>
        prompt.LegalActions?.ActivatableAbilities
            .FirstOrDefault(a => a.PermanentInstanceId == vehicle.InstanceId && a.Kind == "Activated") is { } ability
            ? new ActivateAbilityCommand(vehicle.InstanceId, ability.AbilityId)
            : null;

    /// <summary>What the combat says about <paramref name="creature"/>, at the last prompt of a step.</summary>
    private sealed record Seen(bool Creature, bool Attacking, bool Blocking, int Attackers, int Blockers);

    private static Seen Look(LiveTable t, Permanent creature)
    {
        var combat = t.Facade.Game.Combat!;
        return new Seen(creature.IsEffectivelyCreature(), combat.IsAttacking(creature), combat.IsBlocking(creature),
            combat.AttackingCreatures().Count, combat.BlockingCreatures().Count);
    }

    /// <summary>Alice casts Ensoul Artifact on <paramref name="artifact"/> in her main phase.</summary>
    private static Func<PromptDto, GameCommand?> Ensoul(LiveTable t, Permanent artifact,
        Func<PromptDto, GameCommand?> then)
    {
        var cast = false;
        return p =>
        {
            if (cast || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return then(p);
            cast = true;
            t.TargetOrder.Enqueue(artifact.InstanceId);
            return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, Aura));
        };
    }

    [Theory]
    [InlineData(Vehicle)]
    [InlineData(ArtifactLand)]
    public async Task Rule506_4_AnAttackerThatStopsBeingACreature_LeavesCombat(string name)
    {
        var t = LiveTable.Create(
            new Seat(Hand: [Aura], Battlefield: ["Island", "Island", "Swamp", name, "Hill Giant"]),
            new Seat(Hand: ["Disenchant"], Battlefield: ["Plains", "Plains"]));
        var attacker = On(t, t.Alice, name);
        t.Attack.Add(attacker.InstanceId);
        var cast = false;
        Seen? before = null, after = null, later = null;

        await t.RunAsync(
            Ensoul(t, attacker, _ =>
            {
                if (t.StackCount > 0 || t.Facade.Game.Combat is null) return null;
                if (cast && t.Facade.CurrentPhase == StepStateType.DeclareBlockers) later = Look(t, attacker);
                return null;
            }),
            p =>
            {
                if (t.Facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
                if (!cast)
                {
                    cast = true;
                    before = Look(t, attacker);
                    t.TargetOrder.Enqueue(t.In(t.Alice, ZoneType.Battlefield, Aura).InstanceId);
                    return LiveTable.Cast(t.In(t.Bob, ZoneType.Hand, "Disenchant"));
                }
                if (t.StackCount == 0) after = Look(t, attacker);
                return null;
            });

        t.Problems.Should().BeEmpty();
        before.Should().Be(new Seen(true, true, false, 1, 0));
        after.Should().Be(new Seen(false, false, false, 0, 0), "CR 506.4 removes it from combat");
        later.Should().Be(after);
        t.Bob.LifeTotal.Should().Be(20, "it deals no combat damage (CR 510.1)");
    }

    [Fact]
    public async Task Rule506_4_ACrewedAgainVehicle_DoesNotRejoinTheCombat()
    {
        var t = LiveTable.Create(
            new Seat(Hand: [Aura], Battlefield: [Vehicle, "Island", "Island", "Swamp", "Hill Giant"]),
            new Seat(Hand: ["Disenchant"], Battlefield: ["Plains", "Plains"]));
        var heart = On(t, t.Alice, Vehicle);
        t.Attack.Add(heart.InstanceId);
        var disenchanted = false;
        var crewed = false;
        Seen? after = null;

        await t.RunAsync(
            Ensoul(t, heart, p =>
            {
                if (t.StackCount > 0 || !disenchanted || t.Facade.Game.Combat is null) return null;
                if (!crewed)
                {
                    crewed = true;
                    return Crew(p, heart);
                }
                after = Look(t, heart);
                return null;
            }),
            _ =>
            {
                if (disenchanted || t.Facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
                disenchanted = true;
                t.TargetOrder.Enqueue(t.In(t.Alice, ZoneType.Battlefield, Aura).InstanceId);
                return LiveTable.Cast(t.In(t.Bob, ZoneType.Hand, "Disenchant"));
            });

        t.Problems.Should().BeEmpty();
        after.Should().Be(new Seen(true, false, false, 0, 0), "crewed again, it was never declared (CR 506.4)");
        t.Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(Vehicle)]
    [InlineData(ArtifactLand)]
    public async Task Rule509_1h_ABlockerThatStopsBeingACreature_LeavesTheAttackerBlocked(string name)
    {
        var t = LiveTable.Create(
            new Seat(Hand: [Aura, "Disenchant"], Battlefield: ["Hill Giant", "Island", "Island", "Swamp", "Plains", "Plains"]),
            new Seat(Battlefield: [name]));
        var giant = (Creature)On(t, t.Alice, "Hill Giant");
        var blocker = On(t, t.Bob, name);
        t.Attack.Add(giant.InstanceId);
        t.Blocks.Add((blocker.InstanceId, giant.InstanceId));
        var cast = false;
        Seen? before = null, after = null;
        var blocked = false;
        var damageOnGiant = -1;

        await t.RunAsync(Ensoul(t, blocker, _ =>
        {
            if (t.Facade.Game.Combat is not { } combat || t.StackCount > 0) return null;
            if (t.Facade.CurrentPhase == StepStateType.DeclareBlockers && !cast)
            {
                cast = true;
                before = Look(t, blocker);
                t.TargetOrder.Enqueue(t.In(t.Alice, ZoneType.Battlefield, Aura).InstanceId);
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Disenchant"));
            }
            if (t.Facade.CurrentPhase == StepStateType.DeclareBlockers)
            {
                after = Look(t, blocker);
                blocked = combat.IsBlocked(giant);
            }
            if (t.Facade.CurrentPhase == StepStateType.EndOfCombat) damageOnGiant = giant.Damage;
            return null;
        }));

        t.Problems.Should().BeEmpty();
        before.Should().Be(new Seen(true, false, true, 1, 1));
        after.Should().Be(new Seen(false, false, false, 1, 0), "CR 506.4 removes the blocker");
        blocked.Should().BeTrue("CR 509.1h");
        t.Bob.LifeTotal.Should().Be(20, "a blocked creature with no blocker deals no damage (CR 510.1c)");
        damageOnGiant.Should().BeLessThanOrEqualTo(0, "what left combat deals none (CR 510.1)");
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public async Task Rule506_4b_AGodThatLosesDevotionLeaves_AndOneThatKeepsItStays(int anthems, int attackers)
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Heliod, Sun-Crowned", .. Enumerable.Repeat("Glorious Anthem", anthems), "Hill Giant"]),
            new Seat(Hand: ["Disenchant"], Battlefield: ["Plains", "Plains"]));
        var heliod = On(t, t.Alice, "Heliod, Sun-Crowned");
        t.Attack.Add(heliod.InstanceId);
        var cast = false;
        Seen? after = null;

        await t.RunAsync(
            _ => null,
            _ =>
            {
                if (t.Facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
                if (!cast)
                {
                    cast = true;
                    t.TargetOrder.Enqueue(t.In(t.Alice, ZoneType.Battlefield, "Glorious Anthem").InstanceId);
                    return LiveTable.Cast(t.In(t.Bob, ZoneType.Hand, "Disenchant"));
                }
                if (t.StackCount == 0) after = Look(t, heliod);
                return null;
            });

        t.Problems.Should().BeEmpty();
        after!.Attackers.Should().Be(attackers);
        after.Attacking.Should().Be(attackers == 1);
        after.Creature.Should().Be(attackers == 1);
        t.Bob.LifeTotal.Should().Be(attackers == 1 ? 13 : 20, "5/5 and two Anthems left");
    }

    [Fact]
    public async Task Rule510_4_AGodLosingDevotionAfterFirstStrikeDamage_DealsNoneInTheSecondStep()
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Heliod, Sun-Crowned", "Glorious Anthem", "White Knight"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        var heliod = On(t, t.Alice, "Heliod, Sun-Crowned");
        var knight = On(t, t.Alice, "White Knight");
        t.Attack.AddRange([heliod.InstanceId, knight.InstanceId]);
        var cast = false;
        int? power = null, life = null;

        await t.RunAsync(
            _ => null,
            _ =>
            {
                if (cast || t.Facade.CurrentPhase != StepStateType.CombatDamage) return null;
                cast = true;
                power = ((Creature)knight).Power;
                life = t.Bob.LifeTotal;
                t.TargetOrder.Enqueue(knight.InstanceId);
                return LiveTable.Cast(t.In(t.Bob, ZoneType.Hand, "Lightning Bolt"));
            });

        t.Problems.Should().BeEmpty();
        knight.Zone.Should().Be(ZoneType.Graveyard);
        heliod.IsEffectivelyCreature().Should().BeFalse("three white mana symbols are left");
        power.Should().Be(3);
        life.Should().Be(17);
        t.Bob.LifeTotal.Should().Be(17, "only the first strike damage of the Knight");
    }

    // No playable card takes the creature type from a crewed Vehicle or an animated land during combat, so a
    // later "loses its creature type" effect (CR 613.7) is created. Blood Moon's kind of effect does not (CR 305.7).
    [Theory]
    [InlineData(Vehicle, 2)]
    [InlineData(Vehicle, 4)]
    [InlineData("Mutavault", 2)]
    [InlineData("Mutavault", 4)]
    [InlineData("Faerie Conclave", 2)]
    [InlineData("Faerie Conclave", 4)]
    public async Task Rule506_4_ACrewedOrAnimatedAttackerWhoseTypeIsOverwritten_LeavesCombat(string name, int seats)
    {
        var alice = new Seat(Battlefield: [name, "Grizzly Bears", "Hill Giant", "Island", "Island", "Island"]);
        var t = seats == 2
            ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        var attacker = On(t, t.Alice, name);
        var bears = On(t, t.Alice, "Grizzly Bears");
        t.AttackAnswer = _ => new DeclareAttackersCommand(
            [new(attacker.InstanceId, t.Bob.Id), new(bears.InstanceId, t.Bob.Id)]);
        t.PreferTargets.Add(On(t, t.Alice, "Hill Giant").InstanceId);
        // The default payment may tap the land itself, which could not attack then.
        t.ManaAnswer = _ => new ChooseManaCommand(t.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Island")
            .Take(name == "Mutavault" ? 1 : 2).Select(c => c.InstanceId).ToList());
        var activated = false;
        Seen? before = null, after = null;

        await t.RunAsync(p =>
        {
            if (!activated && t.IsMain && t.StackCount == 0)
            {
                activated = true;
                return Crew(p, attacker);
            }
            if (t.Facade.CurrentPhase == StepStateType.DeclareAttackers && before is null)
            {
                before = Look(t, attacker);
                t.Facade.Game.Services.Effects.Register(new DefinedEffect(
                    new ContinuousEffectDef(Selector.Source,
                        [new LayerPart.Type(TypeChange.Remove(types: [CardType.Creature]))], DurationDef.UntilEndOfTurn),
                    Layer.Type, attacker, fromItself: true, whileOnBattlefield: true));
            }
            if (t.Facade.CurrentPhase == StepStateType.DeclareBlockers) after = Look(t, attacker);
            return null;
        });

        t.Problems.Should().BeEmpty();
        before.Should().Be(new Seen(true, true, false, 2, 0));
        after.Should().Be(new Seen(false, false, false, 1, 0), "CR 506.4 removes it from combat");
        t.Bob.LifeTotal.Should().Be(18, "only the Bears");
    }

    // CR 506.4 takes effect at once: the Knight's two white symbols are gone while Cloudshift has it in
    // exile, so the god leaves combat, and does not rejoin when the Knight is back before anything else is checked.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule506_4_AGodWhoseDevotionBlinksInOneResolution_LeavesCombat(int seats)
    {
        var alice = new Seat(Hand: ["Cloudshift"],
            Battlefield: ["Heliod, Sun-Crowned", "Glorious Anthem", "White Knight", "Hill Giant", "Plains"]);
        var t = seats == 2
            ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        var heliod = On(t, t.Alice, "Heliod, Sun-Crowned");
        var giant = On(t, t.Alice, "Hill Giant");
        t.AttackAnswer = _ => new DeclareAttackersCommand(
            [new(heliod.InstanceId, t.Bob.Id), new(giant.InstanceId, t.Bob.Id)]);
        var cast = false;
        Seen? before = null, after = null;

        await t.RunAsync(_ =>
        {
            if (t.Facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
            if (!cast)
            {
                cast = true;
                before = Look(t, heliod);
                t.TargetOrder.Enqueue(t.In(t.Alice, ZoneType.Battlefield, "White Knight").InstanceId);
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Cloudshift"));
            }
            if (t.StackCount == 0) after ??= Look(t, heliod);
            return null;
        });

        t.Problems.Should().BeEmpty();
        before.Should().Be(new Seen(true, true, false, 2, 0));
        after.Should().Be(new Seen(true, false, false, 1, 0), "a creature again, it is not attacking again (CR 506.4)");
        t.Bob.LifeTotal.Should().Be(16, "only the Hill Giant, 4/4 with the Anthem");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Rule506_4_AtThreeAndFourSeats_TheOtherAttacksGoOn(int seats)
    {
        var rest = Enumerable.Range(0, seats - 2).Select(_ => new Seat()).ToArray();
        Seat[] table =
        [
            new Seat(Hand: [Aura], Battlefield: [Vehicle, "Island", "Island", "Swamp", "Hill Giant"]),
            new Seat(Hand: ["Disenchant"], Battlefield: ["Plains", "Plains"]),
            .. rest,
        ];
        var t = seats == 3
            ? LiveTable.Create(table[0], table[1], table[2])
            : LiveTable.Create(table[0], table[1], table[2], table[3]);
        var heart = On(t, t.Alice, Vehicle);
        var giant = On(t, t.Alice, "Hill Giant");
        var carol = t.Carol;
        t.AttackAnswer = _ => new DeclareAttackersCommand(
            [new(heart.InstanceId, t.Bob.Id), new(giant.InstanceId, carol.Id)]);
        var cast = false;

        await t.RunAsync(
            Ensoul(t, heart, _ => null),
            _ =>
            {
                if (cast || t.Facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
                cast = true;
                t.TargetOrder.Enqueue(t.In(t.Alice, ZoneType.Battlefield, Aura).InstanceId);
                return LiveTable.Cast(t.In(t.Bob, ZoneType.Hand, "Disenchant"));
            });

        t.Problems.Should().BeEmpty();
        cast.Should().BeTrue();
        t.Bob.LifeTotal.Should().Be(20);
        carol.LifeTotal.Should().Be(17, "the other attacker goes on");
    }

    // A game saved after the attacker left combat, replayed to the same prompt, has the same combat;
    // a simulated copy taken there (the bot's search) has it too.
    [Fact]
    public async Task Rule506_4_ASavedAndACopiedGameMidCombat_KeepTheAttackerOut()
    {
        static (LiveTable Table, Permanent Heart) Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: [Aura], Battlefield: [Vehicle, "Island", "Island", "Swamp", "Hill Giant"]),
                new Seat(Hand: ["Disenchant"], Battlefield: ["Plains", "Plains"]));
            table.KeepOpeningHands = true;
            return (table, On(table, table.Alice, Vehicle));
        }

        var (t, heart) = Position();
        var giant = On(t, t.Alice, "Hill Giant");
        t.Attack.AddRange([heart.InstanceId, giant.InstanceId]);
        var cast = false;
        GameSnapshot? snapshot = null;
        (List<Guid> Attacking, List<Guid> Copied)? live = null;

        await t.RunAsync(
            Ensoul(t, heart, _ => null),
            _ =>
            {
                if (t.Facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
                if (!cast)
                {
                    cast = true;
                    t.TargetOrder.Enqueue(t.In(t.Alice, ZoneType.Battlefield, Aura).InstanceId);
                    return LiveTable.Cast(t.In(t.Bob, ZoneType.Hand, "Disenchant"));
                }
                if (t.StackCount > 0 || snapshot is not null) return null;
                snapshot = t.Facade.SaveSnapshot();
                var copy = GameStateCloner.Clone(t.Facade.Seats).Players[0].Game!;
                live = (Attackers(t.Facade.Game), Attackers(copy));
                return null;
            });

        t.Problems.Should().BeEmpty();
        live!.Value.Attacking.Should().Equal(giant.InstanceId);
        live.Value.Copied.Should().Equal(giant.InstanceId);
        using var restored = await GameFacade.FromSnapshot(snapshot!, () => Position().Table.Facade)
            .WaitAsync(HangGuard.Bound);
        restored.Game.Combat!.AttackingCreatures().Select(c => c.Name).Should().Equal("Hill Giant");
        restored.Bob.LifeTotal.Should().Be(20);

        static List<Guid> Attackers(Majik.Core.Game.Game game) =>
            game.Combat!.AttackingCreatures().Select(c => c.InstanceId).ToList();
    }

    // CR 800.4a, 506.4 — the Aura's owner concedes while combat damage is being divided: the Aura
    // leaves with them, and the attacker is out before anything is assigned.
    [Fact]
    public async Task Rule800_4a_TheAuraLeavingWithItsPlayerDuringDamageAssignment_TakesTheAttackerOut()
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Consulate Dreadnought"]),
            new Seat(Battlefield: ["Hill Giant", "Grizzly Bears"]),
            new Seat(Battlefield: [Aura]));
        var dreadnought = On(t, t.Alice, "Consulate Dreadnought");
        var blockers = new[] { On(t, t.Bob, "Hill Giant"), On(t, t.Bob, "Grizzly Bears") };
        ((Permanent)t.In(t.Carol, ZoneType.Battlefield, Aura)).AttachTo(dreadnought);
        t.Attack.Add(dreadnought.InstanceId);
        t.AttackAnswer = _ => new DeclareAttackersCommand([new(dreadnought.InstanceId, t.Bob.Id)]);
        t.Blocks.AddRange(blockers.Select(b => (b.InstanceId, dreadnought.InstanceId)));
        Task? conceded = null;
        t.CancelPrompt = p =>
        {
            if (conceded is not null || !p.ExpectedKinds.Contains(nameof(ChooseDamageDivisionCommand))) return false;
            conceded = t.Facade.ConcedeAsync(t.Carol.Id);
            return true;
        };

        bool? attacking = null;

        await t.RunAsync(_ =>
        {
            if (conceded is not null && t.Facade.Game.Combat is { } combat) attacking ??= combat.IsAttacking(dreadnought);
            return null;
        });

        conceded.Should().NotBeNull("two blockers make the attacker's damage a division");
        t.Problems.Should().BeEmpty();
        dreadnought.IsEffectivelyCreature().Should().BeFalse();
        attacking.Should().BeFalse("CR 506.4 removes it from combat");
        blockers.Cast<Creature>().Select(b => (b.Zone, b.Damage))
            .Should().Equal((ZoneType.Battlefield, 0), (ZoneType.Battlefield, 0));
    }
}
