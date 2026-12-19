using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class CollectiveResistanceInAGameTests
{
    private const string Resistance = "Collective Resistance";
    private const string Artifact = "Mind Stone";
    private const string Enchantment = "Ghostly Prison";
    private const string Creature = "Grizzly Bears";

    /// <summary>CR 304.1, 608.2c, 701.8a, 702.120a, 514.2.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Resistance, 1)]
    [Validates(Resistance, 2, 1, 2, 3)]
    public async Task EscalatingAllThreeModes_PaysForEachExtra_AndResolvesInPrintedOrder(int seats)
    {
        var alice = new Seat(Hand: [Resistance], Battlefield: [Creature, "Centaur Courser", "Forest", "Forest", "Forest", "Wastes"]);
        var bob = new Seat(Battlefield: [Artifact, Enchantment]);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Resistance);
        var target = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Creature);
        var other = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Centaur Courser");
        var lands = table.Alice.Zones.Battlefield.GetCards().OfType<Land>().ToArray();
        var destroyed = new List<(string Name, bool HasHexproof, bool HasIndestructible)>();
        (bool HasHexproof, bool HasIndestructible)? whileResolved = null;
        (bool HasHexproof, bool HasIndestructible)? onOther = null;
        (bool HasHexproof, bool HasIndestructible)? nextTurn = null;
        (int Tapped, int Floating)? payment = null;
        var cast = false;

        table.ChoiceAnswer = p => ChooseModes(p, 2, 1, 0);
        table.PreferTargets.Add(target.InstanceId);
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard)
            {
                var (hexproof, indestructible) = Protection(target);
                destroyed.Add((move.Card.Name, hexproof, indestructible));
            }
        });
        facade.EventBus.Subscribe<TurnStartedEvent>(turn =>
        {
            if (turn.TurnNumber == 2) nextTurn = Protection(target);
        });

        await table.RunAsync(_ =>
        {
            if (facade.ActivePlayerId != table.Bob.Id || !table.IsMain || table.StackCount != 0) return null;
            if (!cast)
            {
                cast = true;
                return LiveTable.Cast(spell);
            }
            if (spell.Zone == ZoneType.Graveyard)
            {
                whileResolved = Protection(target);
                onOther = Protection(other);
                payment = (lands.Count(land => land.IsTapped), table.Alice.ManaPool.Total);
            }
            return null;
        }, maxTurns: 2, firstPlayerSlot: 1);

        table.Problems.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        payment.Should().Be((4, 0), "{1}{G} plus {G} for each additional mode");
        destroyed.Should().Equal((Artifact, false, false), (Enchantment, false, false));
        whileResolved.Should().Be((true, true));
        onOther.Should().Be((false, false));
        nextTurn.Should().Be((false, false), "both keywords end at cleanup");
    }

    /// <summary>CR 601.2f–h and 702.120a. The extra green mana must be affordable before payment.</summary>
    [Theory]
    [InlineData(1, 1)] // Only the base cost, with two modes chosen.
    [InlineData(2, 2)] // Enough mana overall, one green short for three modes.
    [Validates(Resistance, 1)]
    public async Task UnaffordableEscalation_LeavesTheSpellInHand_AndPaysNothing(int forests, int wastes)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Resistance], Battlefield: [Creature, .. Enumerable.Repeat("Forest", forests), .. Enumerable.Repeat("Wastes", wastes)]),
            new Seat(Battlefield: [Artifact, Enchantment]));
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Resistance);
        var lands = table.Alice.Zones.Battlefield.GetCards().OfType<Land>().ToArray();
        var reversed = new List<CastReversedEvent>();
        facade.EventBus.Subscribe<CastReversedEvent>(e =>
        {
            if (ReferenceEquals(e.Card, spell)) reversed.Add(e);
        });
        table.ChoiceAnswer = p => forests == 1 ? ChooseModes(p, 1, 0) : ChooseModes(p, 2, 1, 0);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        var refusal = reversed.Should().ContainSingle().Subject;
        refusal.Reason.Should().Contain("Cannot pay Escalate cost");
        refusal.Kept.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Hand);
        lands.Should().HaveCount(forests + wastes).And.OnlyContain(land => !land.IsTapped);
        table.Alice.ManaPool.Total.Should().Be(0);
        table.Bob.Zones.Graveyard.GetCards().Should().BeEmpty();
        Protection((Permanent)table.In(table.Alice, ZoneType.Battlefield, Creature)).Should().Be((false, false));
    }

    private static ChoiceCommand? ChooseModes(PromptDto prompt, params int[] indices) =>
        prompt.ModeOptions is { Count: 3 } && prompt.ChoiceOptions is { Count: 3 } options && prompt.ChoiceView is { } choice
            ? new ChoiceCommand(choice.Kind, indices.Select(index => options[index].Id).ToArray())
            : null;

    private static (bool HasHexproof, bool HasIndestructible) Protection(Permanent creature) =>
        (CombatAbilities.HasKeyword(creature, "Hexproof"), CombatAbilities.HasIndestructible(creature));
}
