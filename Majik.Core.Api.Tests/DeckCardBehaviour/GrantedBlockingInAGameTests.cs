using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(CreatureBlockingGrantFamily.FamilyName, EquipmentCountBlockingGrantFamily.FamilyName,
    ControllerBlockingGrantFamily.FamilyName, AttachedBlockingGrantFamily.FamilyName)]
public sealed class GrantedBlockingInAGameTests
{
    // Named games: each card's grant has its own condition (CR 509.1b), so each is played by the test written for it.
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
    {
        var games = new GrantedBlockingInAGameTests();
        return name switch
        {
            "High Ground" => games.GlobalGrantsFollowControlAtThreeSeats_AndRemovingOneAfterBlocksKeepsThePairs(),
            "Brave the Sands" => games.BraveTheSandsGrantsVigilanceAndCapacityToItsOwnCreatures(),
            "Cenn's Tactician" => games.TacticianReadsTheCurrentCounterOnTheDeclaredBlocker(remove: false),
            "Kemba's Legion" => games.KembaCountsOnlyItsOwnAttachments_AndCloneDoesNotCopyThem(),
            "Foriysian Totem" => games.TheAnimatedTotemCanBlockTwoAndRevertsAtCleanup(),
            "Echo Circlet" => games.ReequipMovesTheStaticPermission(name, 0, 2),
            "Vanguard's Shield" => games.ReequipMovesTheStaticPermission(name, 3, 2),
            "Entangler" => games.AuraEnchantsACreatureAndItsPermissionMovesWithIt(name, 0, 3),
            "Iona's Blessing" => games.AuraEnchantsACreatureAndItsPermissionMovesWithIt(name, 2, 2),
            _ => throw new InvalidOperationException($"{name} has no granted blocking game."),
        };
    });

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    [Fact]
    [Validates("High Ground", 1)]
    public async Task GlobalGrantsFollowControlAtThreeSeats_AndRemovingOneAfterBlocksKeepsThePairs()
    {
        var table = LiveTable.Create(Attackers(),
            new Seat(Battlefield: ["High Ground", "High Ground", "Darksteel Myr"]),
            new Seat(Battlefield: ["Darksteel Myr"]));
        using var facade = table.Facade;
        var effects = facade.Game.Services.Effects;
        var bob = Find(table, table.Bob, "Darksteel Myr");
        var carol = Find(table, table.Carol, "Darksteel Myr");
        var sources = table.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == "High Ground").ToArray();
        var attackers = AttackIds(table);
        table.AttackAnswer = _ => new DeclareAttackersCommand(
            [.. attackers.Take(3).Select(id => new AttackerDeclarationDto(id, table.Bob.Id)),
                .. attackers.Skip(3).Select(id => new AttackerDeclarationDto(id, table.Carol.Id))]);
        var pairs = Declare(table, bob, attackers.Take(2));
        var carolPairs = Declare(table, carol, attackers.Skip(3));
        var changed = false;
        var removed = false;
        await table.RunAsync(_ =>
        {
            if (facade.CurrentPhase == StepStateType.DeclareAttackers && !changed)
            {
                changed = true;
                effects.BlockingCapacity(bob).Should().Be(3);
                effects.Register(ControlEffects.Gain(sources[0], table.Carol));
                effects.Register(AbilityEffects.LoseAll(bob));
            }
            if (facade.CurrentPhase == StepStateType.DeclareBlockers && pairs.Count == 2 && !removed)
            {
                removed = true;
                facade.Game.Services.Zones.MoveCard(sources[1], ZoneType.Battlefield, ZoneType.Exile);
                effects.BlockingCapacity(bob).Should().Be(1);
                facade.Game.Services.Zones.MoveCard(sources[1], ZoneType.Exile, ZoneType.Battlefield);
                effects.BlockingCapacity(bob).Should().Be(2);
            }
            return null;
        });

        table.Problems.Should().BeEmpty();
        removed.Should().BeTrue();
        Offer(table, bob).AttackerIds.Should().Equal(attackers.Take(3));
        Offer(table, bob).MaxAttackers.Should().Be(2);
        Offer(table, carol).AttackerIds.Should().Equal(attackers.Skip(3));
        Offer(table, carol).MaxAttackers.Should().Be(2);
        pairs.Should().Equal(attackers.Take(2));
        carolPairs.Should().Equal(attackers.Skip(3));
        table.Bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    [Validates("Brave the Sands", 1)]
    [Validates("Brave the Sands", 2)]
    public async Task BraveTheSandsGrantsVigilanceAndCapacityToItsOwnCreatures()
    {
        var table = LiveTable.Create(Attackers(3),
            new Seat(Battlefield: ["Brave the Sands", "Darksteel Myr"]));
        using var facade = table.Facade;
        var blocker = Find(table, table.Bob, "Darksteel Myr");
        table.Attack.AddRange(AttackIds(table));
        var pairs = Declare(table, blocker, table.Attack.Take(2));
        table.BobAttacks.Add((blocker.InstanceId, () => table.Alice.Id));
        var attacked = false;
        await table.RunAsync(_ => null, _ =>
        {
            if (!table.AliceTurn && facade.CurrentPhase == StepStateType.DeclareAttackers)
            {
                attacked = true;
                blocker.IsTapped.Should().BeFalse();
            }
            return null;
        }, maxTurns: 2);

        table.Problems.Should().BeEmpty();
        attacked.Should().BeTrue();
        Offer(table, blocker).MaxAttackers.Should().Be(2);
        pairs.Should().Equal(table.Attack.Take(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates("Cenn's Tactician", 1)]
    [Validates("Cenn's Tactician", 2)]
    public async Task TacticianReadsTheCurrentCounterOnTheDeclaredBlocker(bool remove)
    {
        var table = LiveTable.Create(Attackers(3),
            new Seat(Battlefield: ["Cenn's Tactician", "Yotian Soldier", "Grizzly Bears", "Plains"]));
        using var facade = table.Facade;
        var tactician = Find(table, table.Bob, "Cenn's Tactician");
        var soldier = Find(table, table.Bob, "Yotian Soldier");
        table.PreferTargets.Add(soldier.InstanceId);
        table.Attack.AddRange(AttackIds(table));
        var count = remove ? 1 : 2;
        var pairs = Declare(table, soldier, table.Attack.Take(count));
        var sent = false;
        var resolved = false;
        await table.RunAsync(_ => null, prompt =>
        {
            if (facade.CurrentPhase != StepStateType.DeclareAttackers || table.StackCount != 0) return null;
            if (!sent)
            {
                sent = true;
                return Activate(prompt, tactician);
            }
            if (resolved) return null;
            resolved = true;
            soldier.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
            tactician.IsTapped.Should().BeTrue();
            if (remove) soldier.Counters.Remove(CounterType.PlusOnePlusOne);
            return null;
        });

        table.Problems.Should().BeEmpty();
        resolved.Should().BeTrue();
        Offer(table, soldier).MaxAttackers.Should().Be(count);
        Offer(table, Find(table, table.Bob, "Grizzly Bears")).MaxAttackers.Should().Be(1);
        pairs.Should().Equal(table.Attack.Take(count));
    }

    [Fact]
    [Validates("Kemba's Legion", 1)]
    [Validates("Kemba's Legion", 2)]
    public async Task KembaCountsOnlyItsOwnAttachments_AndCloneDoesNotCopyThem()
    {
        var table = LiveTable.Create(Attackers(4), new Seat(Hand: ["Clone"],
            Battlefield: ["Kemba's Legion", "Bonesplitter", "Bone Saw", "Darksteel Myr",
                "Island", "Island", "Island", "Island"]));
        using var facade = table.Facade;
        var effects = facade.Game.Services.Effects;
        var legion = Find(table, table.Bob, "Kemba's Legion");
        var other = Find(table, table.Bob, "Darksteel Myr");
        var gear = Find(table, table.Bob, "Bonesplitter");
        gear.AttachTo(legion);
        Find(table, table.Bob, "Bone Saw").AttachTo(legion);
        var clone = (Permanent)table.In(table.Bob, ZoneType.Hand, "Clone");
        var attackers = AttackAfterBobsTurn(table);
        table.PreferTargets.Add(legion.InstanceId);
        table.BobAttacks.Add((legion.InstanceId, () => table.Alice.Id));
        var pairs = Declare(table, legion, attackers.Take(2));
        var moved = false;
        await table.RunAsync(_ =>
        {
            if (!table.BobHadATurn || moved || facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
            moved = true;
            effects.BlockingCapacity(legion).Should().Be(3);
            effects.BlockingCapacity(clone).Should().Be(1);
            gear.AttachTo(other);
            return null;
        }, prompt =>
        {
            if (table.AliceTurn) return null;
            if (table.IsMain && clone.Zone == ZoneType.Hand) return LiveTable.Cast(clone);
            if (facade.CurrentPhase == StepStateType.DeclareAttackers) legion.IsTapped.Should().BeFalse();
            return null;
        }, maxTurns: facade.Seats.Count + 1);

        table.Problems.Should().BeEmpty();
        moved.Should().BeTrue();
        Offer(table, legion).MaxAttackers.Should().Be(2);
        Offer(table, clone).MaxAttackers.Should().Be(1);
        pairs.Should().Equal(attackers.Take(2));
    }

    [Theory]
    [InlineData("Echo Circlet", 0, 2)]
    [InlineData("Vanguard's Shield", 3, 2)]
    [Validates("Echo Circlet", 1)]
    [Validates("Echo Circlet", 2)]
    [Validates("Vanguard's Shield", 1)]
    [Validates("Vanguard's Shield", 2)]
    public async Task ReequipMovesTheStaticPermission(string name, int boost, int capacity)
    {
        var table = LiveTable.Create(Attackers(3),
            new Seat(Battlefield: [name, "Darksteel Myr", "Grizzly Bears", .. Enumerable.Repeat("Wastes", 6)]));
        using var facade = table.Facade;
        var equipment = Find(table, table.Bob, name);
        var first = Find(table, table.Bob, "Grizzly Bears");
        var second = Find(table, table.Bob, "Darksteel Myr");
        var attackers = AttackAfterBobsTurn(table);
        table.TargetOrder.Enqueue(first.InstanceId);
        table.TargetOrder.Enqueue(second.InstanceId);
        var pairs = Declare(table, second, attackers.Take(capacity));
        var sent = 0;
        await table.RunAsync(_ => null, prompt =>
        {
            if (table.AliceTurn || !table.IsMain || table.StackCount != 0 || sent == 2) return null;
            if (sent++ == 1)
            {
                equipment.AttachedTo.Should().BeSameAs(first);
                first.GetEffectiveToughness().Should().Be(2 + boost);
            }
            return Activate(prompt, equipment);
        }, maxTurns: facade.Seats.Count + 1);

        table.Problems.Should().BeEmpty();
        sent.Should().Be(2);
        equipment.AttachedTo.Should().BeSameAs(second);
        Offer(table, first).MaxAttackers.Should().Be(1);
        Offer(table, second).MaxAttackers.Should().Be(capacity);
        first.GetEffectiveToughness().Should().Be(2);
        second.GetEffectiveToughness().Should().Be(1 + boost);
        pairs.Should().Equal(attackers.Take(capacity));
    }

    [Theory]
    [InlineData("Entangler", 0, 3)]
    [InlineData("Iona's Blessing", 2, 2)]
    [Validates("Entangler", 1)]
    [Validates("Entangler", 2)]
    [Validates("Iona's Blessing", 1)]
    [Validates("Iona's Blessing", 2)]
    public async Task AuraEnchantsACreatureAndItsPermissionMovesWithIt(string name, int boost, int capacity)
    {
        var table = LiveTable.Create(Attackers(3), new Seat(Hand: [name],
            Battlefield: ["Grizzly Bears", "Darksteel Myr", "Plains", "Plains", "Plains", "Plains"]));
        using var facade = table.Facade;
        var aura = (Permanent)table.In(table.Bob, ZoneType.Hand, name);
        var first = Find(table, table.Bob, "Grizzly Bears");
        var second = Find(table, table.Bob, "Darksteel Myr");
        var attackers = AttackAfterBobsTurn(table);
        table.PreferTargets.Add(first.InstanceId);
        var pairs = Declare(table, second, attackers.Take(capacity));
        var moved = false;
        var cast = false;
        await table.RunAsync(_ =>
        {
            if (!table.BobHadATurn || moved || facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
            moved = true;
            aura.AttachedTo.Should().BeSameAs(first);
            first.GetEffectivePower().Should().Be(2 + boost);
            first.HasEffectiveKeyword("Vigilance").Should().Be(boost != 0);
            aura.AttachAura(second);
            return null;
        }, _ =>
        {
            if (cast || table.AliceTurn || !table.IsMain || table.StackCount != 0) return null;
            cast = true;
            return LiveTable.Cast(aura);
        }, maxTurns: facade.Seats.Count + 1);

        table.Problems.Should().BeEmpty();
        moved.Should().BeTrue();
        Offer(table, first).MaxAttackers.Should().Be(1);
        Offer(table, second).MaxAttackers.Should().Be(capacity);
        first.GetEffectiveToughness().Should().Be(2);
        second.GetEffectiveToughness().Should().Be(1 + boost);
        second.HasEffectiveKeyword("Vigilance").Should().Be(boost != 0);
        pairs.Should().Equal(attackers.Take(capacity));
    }

    [Fact]
    [Validates("Foriysian Totem", 1)]
    public async Task TotemTapsForRedMana()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Foriysian Totem"]), new Seat());
        using var facade = table.Facade;
        var totem = Find(table, table.Alice, "Foriysian Totem");
        var sent = false;
        var paid = false;
        await table.RunAsync(_ =>
        {
            if (!sent)
            {
                sent = true;
                return new ActivateManaAbilityCommand(totem.InstanceId, "R");
            }
            if (!paid)
            {
                totem.IsTapped.Should().BeTrue();
                table.Alice.ManaPool.Red.Should().Be(1);
                paid = true;
            }
            return null;
        });
        table.Problems.Should().BeEmpty();
        paid.Should().BeTrue();
    }

    [Fact]
    [Validates("Foriysian Totem", 2)]
    [Validates("Foriysian Totem", 3)]
    public async Task TheAnimatedTotemCanBlockTwoAndRevertsAtCleanup()
    {
        var table = LiveTable.Create(Attackers(3), new Seat(Battlefield:
            ["Foriysian Totem", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]));
        using var facade = table.Facade;
        var totem = Find(table, table.Bob, "Foriysian Totem");
        table.Attack.AddRange(AttackIds(table));
        var pairs = Declare(table, totem, table.Attack.Take(2));
        var lands = table.Bob.Zones.Battlefield.GetCards().Where(c => c.Name == "Mountain")
            .Select(c => c.InstanceId).ToArray();
        table.ManaAnswer = _ => new ChooseManaCommand(lands);
        var sent = false;
        table.Observe = prompt =>
        {
            if (prompt.BlockOptions is null) return;
            totem.GetEffectivePower().Should().Be(4);
            totem.GetEffectiveToughness().Should().Be(4);
            totem.GetEffectiveColors().Should().Equal(ManaColor.Red);
            totem.GetEffectiveSubtypes().Should().Equal(CardSubtype.Giant);
            totem.HasEffectiveKeyword("Trample").Should().BeTrue();
        };
        await table.RunAsync(_ => null, _ =>
        {
            if (sent || facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
            sent = true;
            totem.IsEffectivelyCreature().Should().BeFalse();
            facade.Game.Services.Effects.Register(TypeEffects.Animation(totem, [CardSubtype.Golem]));
            facade.Game.Services.Effects.Register(PtEffects.AnimatedBasePt(totem, 2, 4));
            facade.Game.Services.Effects.BlockingCapacity(totem).Should().Be(2);

            return new ActivateAbilityCommand(totem.InstanceId, totem.Abilities.OfType<ActivatedAbility>().Single().Id);
        });

        table.Problems.Should().BeEmpty();
        Offer(table, totem).MaxAttackers.Should().Be(2);
        pairs.Should().Equal(table.Attack.Take(2));
        totem.IsEffectivelyCreature().Should().BeFalse();
        facade.Game.Services.Effects.BlockingCapacity(totem).Should().Be(1);
    }

    private static Seat Attackers(int count = 5) => new(Battlefield: [.. Enumerable.Repeat("Memnite", count)]);

    private static Guid[] AttackIds(LiveTable table) =>
        table.Alice.Zones.Battlefield.GetCards().Select(c => c.InstanceId).ToArray();

    private static Guid[] AttackAfterBobsTurn(LiveTable table)
    {
        var attackers = AttackIds(table);
        table.AttackAnswer = prompt => prompt.PlayerId != table.Alice.Id ? null
            : new DeclareAttackersCommand(table.BobHadATurn
                ? [.. attackers.Select(id => new AttackerDeclarationDto(id, table.Bob.Id))]
                : []);
        return attackers;
    }

    private static Permanent Find(LiveTable table, Player player, string name) =>
        (Permanent)table.In(player, ZoneType.Battlefield, name);

    private static List<Guid> Declare(LiveTable table, Permanent blocker, IEnumerable<Guid> attackers)
    {
        table.Blocks.AddRange(attackers.Select(a => (blocker.InstanceId, a)));
        var pairs = new List<Guid>();
        table.Facade.EventBus.Subscribe<CreatureBlocksEvent>(e =>
        {
            if (e.Blocker.InstanceId == blocker.InstanceId) pairs.Add(e.BlockedAttacker.InstanceId);
        });
        return pairs;
    }

    private static BlockOptionDto Offer(LiveTable table, Permanent blocker) =>
        table.Prompts.SelectMany(p => p.BlockOptions ?? []).Single(o => o.BlockerId == blocker.InstanceId);

    private static ActivateAbilityCommand Activate(PromptDto prompt, ICard card) =>
        new(card.InstanceId, prompt.LegalActions!.ActivatableAbilities.Single(a => a.PermanentInstanceId == card.InstanceId).AbilityId);
}
