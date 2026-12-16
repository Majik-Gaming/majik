using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WitherLinesInAGameTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("Wither")]
    [InlineData("Infect")]
    [InlineData("lose abilities")]
    public async Task ATransferredCopyUsesItsCurrentAbilitiesAndItsCurrentController(string? change)
    {
        using var game = NewGame(threeSeats: true);
        var original = (Permanent)game.Place(game.Alice, "Harvest Gwyllion");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueFromPile(original);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        await game.ResolveAsync();
        game.Services.Effects.Compute(copy).Name.Should().Be(original.Name);
        game.Services.Effects.Register(ControlEffects.Gain(copy, game.Carol));
        copy.Owner.Should().BeSameAs(game.Alice);
        copy.Controller.Should().BeSameAs(game.Carol);
        game.Place(game.Carol, "Vorinclex, Monstrous Raider");
        var recipient = (Permanent)game.Place(game.Bob, "Hover Barrier");

        copy.ClearSummoningSickness();
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            if (change is not null)
                game.Services.Effects.Register(change == "lose abilities"
                    ? AbilityEffects.LoseAll(copy)
                    : AbilityEffects.Grant(copy, change));
            return PriorityAction.Pass;
        });

        var placements = game.Record<CounterAddedEvent>();
        var marks = game.Record<CombatDamageDealtEvent>();
        var marked = 0;
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(e =>
        {
            if (e.Source == copy && e.TargetCard == recipient) marked = recipient.MarkedDamage;
        });
        var combat = await KeywordLines.Fight(game, game.Carol, game.Bob, [copy], (recipient, copy));
        var hit = marks.Should().ContainSingle(e => e.Source == copy && e.TargetCard == recipient).Subject;
        hit.Amount.Should().BePositive();
        combat.Blocked(recipient, copy).Should().BeTrue();

        if (change == "lose abilities")
        {
            marked.Should().Be(hit.Amount);
            placements.Should().BeEmpty();
        }
        else
        {
            marked.Should().Be(0);
            // Vorinclex doubles Carol's placement. It would halve either opponent's placement.
            var placement = placements.Should().ContainSingle(e => e.Target == recipient).Subject;
            placement.Amount.Should().Be(2 * hit.Amount);
            recipient.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(placement.Amount);
        }
        game.Players.Should().OnlyContain(p => p.LifeTotal == 20 && p.PoisonCounters == 0);
    }

    [Fact]
    public async Task AWitherAttackerThatBlinksCannotDealCombatDamage()
    {
        using var game = NewGame(threeSeats: true);
        var source = (Permanent)game.Place(game.Alice, "Harvest Gwyllion");
        var recipient = (Permanent)game.Place(game.Bob, "Hover Barrier");
        var shift = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.Place(game.Alice, "Plains");
        var before = source.Ref;
        game.Script(game.Alice).QueueTargets([source]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers,
            _ => new PriorityAction.CastSpell(shift, [source]));
        var combat = await KeywordLines.Fight(game, game.Alice, [source], (recipient, source));

        combat.Blocked(recipient, source).Should().BeTrue();
        shift.Zone.Should().Be(ZoneType.Graveyard);
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.Ref.Should().NotBe(before);
        combat.Damage.Should().BeEmpty();
        recipient.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public async Task NoncombatWitherPlacesOnlyTheCountersThatSurvivePrevention(int prevention, int expected)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Harvest Gwyllion");
        var recipient = (Permanent)game.Place(game.Bob, "Hover Barrier");
        if (prevention > 0)
            game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(recipient, prevention, source));
        var damage = game.Record<DamageDealtEvent>();
        var counters = game.Record<CounterAddedEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Prey Upon", "G", source, recipient);
        await game.ResolveAsync();

        damage.Where(e => e.SourceCard == source && e.TargetCard == recipient).Select(e => e.Amount)
            .Should().Equal(expected == 0 ? [] : [expected]);
        counters.Where(e => e.Target == recipient).Select(e => e.Amount)
            .Should().Equal(expected == 0 ? [] : [expected]);
        recipient.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(expected);
        recipient.MarkedDamage.Should().Be(0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    public async Task EachSimultaneousHitReplacesItsOwnPlacementThenOpposedCountersCancel(int hits)
    {
        using var game = NewGame();
        game.Place(game.Bob, "Vizier of Remedies");
        var attackers = Enumerable.Range(0, hits)
            .Select(_ => (Permanent)game.Place(game.Alice, "Harvest Gwyllion")).ToArray();
        var targets = Enumerable.Range(0, hits)
            .Select(_ => (Permanent)game.Place(game.Bob, "Hover Barrier")).ToArray();
        foreach (var target in targets) CountersService.Add(target, CounterType.PlusOnePlusOne, 1);
        var placements = game.Record<CounterAddedEvent>();
        var combat = await KeywordLines.Fight(game, game.Alice, attackers, targets.Zip(attackers).ToArray());

        var witherHits = combat.Damage.Where(e => attackers.Contains(e.Source)).ToArray();
        var returnHits = combat.Damage.Where(e => targets.Contains(e.Source)).ToArray();
        witherHits.Should().HaveCount(hits).And.OnlyContain(e => e.Amount == 2);
        returnHits.Should().HaveCount(hits).And.OnlyContain(e => e.Amount == 1);
        placements.Should().HaveCount(hits).And.OnlyContain(e => e.Amount == 1 && e.CounterType == CounterType.MinusOneMinusOne);
        placements.Select(e => e.Target).Should().BeEquivalentTo(targets);
        targets.Should().OnlyContain(p => p.Zone == ZoneType.Battlefield
            && p.Counters.Count(CounterType.PlusOnePlusOne) == 0 && p.Counters.Count(CounterType.MinusOneMinusOne) == 0);
    }
}
