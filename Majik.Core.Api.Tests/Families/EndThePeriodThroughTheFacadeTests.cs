using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Time Stop and Merciful Mandate in games played through the facade, every card cast from hand with its mana
/// (CR 725.1, 725.2).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class EndThePeriodThroughTheFacadeTests
{
    private static readonly string[] SixIslands = [.. Enumerable.Repeat("Island", 6)];

    private static LiveTable Table(int seats, Seat alice, Seat bob) =>
        seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());

    private static List<StepStateType> Steps(LiveTable table)
    {
        var steps = new List<StepStateType>();
        table.Facade.EventBus.Subscribe<StepStartedEvent>(e => steps.Add(e.StepType));
        return steps;
    }

    // CR 514.1, 514.2, 725.1d, 725.1e: the discard, the damage and the boost are the cleanup step's; "at the beginning of
    // the end step" waits for the next one.
    [Theory]
    [InlineData(2, StepStateType.Upkeep)]
    [InlineData(4, StepStateType.Draw)]
    [InlineData(2, StepStateType.PreCombatMain)]
    [InlineData(4, StepStateType.BeginningOfCombat)]
    [InlineData(2, StepStateType.DeclareAttackers)]
    [InlineData(4, StepStateType.DeclareBlockers)]
    [InlineData(2, StepStateType.CombatDamage)]
    [InlineData(4, StepStateType.EndOfCombat)]
    [InlineData(2, StepStateType.PostCombatMain)]
    [InlineData(4, StepStateType.End)]
    public async Task OnAnOpponentsTurn_EachStepSkipsToOneCleanup(int seats, StepStateType at)
    {
        var table = Table(seats,
            new Seat(Hand: ["Giant Growth", "Shock", .. Enumerable.Repeat("Opt", 8)],
                Battlefield: ["Ball Lightning", "Grizzly Bears", "Forest", "Mountain"]),
            new Seat(Hand: ["Time Stop"], Battlefield: SixIslands));
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        table.KeepHand = _ => true;
        var steps = Steps(table);
        var bears = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var ball = table.In(table.Alice, ZoneType.Battlefield, "Ball Lightning");
        table.PreferTargets.Add(bears.InstanceId);
        table.Attack.Add(ball.InstanceId);
        var stop = table.In(table.Bob, ZoneType.Hand, "Time Stop");
        (int Damage, int Power) during = default, after = default;
        var hand = -1;
        var ballAfter = ZoneType.Library;
        GameCommand? Alice(PromptDto p)
        {
            if (!table.AliceTurn || facade.CurrentPhase != at || table.StackCount > 0) return null;
            var next = table.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Giant Growth")
                ?? table.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Shock");
            return next is null ? null : LiveTable.Cast(next);
        }
        GameCommand? Bob(PromptDto p)
        {
            if (p.PlayerId != table.Bob.Id) return null;
            if (facade.ActivePlayerId == table.Bob.Id && hand < 0)
            {
                after = (bears.MarkedDamage, bears.GetEffectivePower());
                hand = table.Alice.Zones.Hand.Count;
                ballAfter = ball.Zone;
            }
            if (!table.AliceTurn || facade.CurrentPhase != at || table.StackCount > 0 || stop.Zone != ZoneType.Hand) return null;
            during = (bears.MarkedDamage, bears.GetEffectivePower());
            return LiveTable.Cast(stop);
        }

        await table.RunAsync(Alice, Bob, maxTurns: 2);

        table.Problems.Should().BeEmpty();
        during.Should().Be((2, 5));
        stop.Zone.Should().Be(ZoneType.Exile);
        after.Should().Be((0, 2));
        hand.Should().Be(7);
        ballAfter.Should().Be(at == StepStateType.End ? ZoneType.Graveyard : ZoneType.Battlefield);
        ball.Zone.Should().Be(ZoneType.Graveyard, "the next end step has its trigger");
        var first = steps.Take(steps.IndexOf(StepStateType.Untap, 1)).ToList();
        first[^2..].Should().Equal(at, StepStateType.Cleanup);
        first.Count(s => s == StepStateType.Cleanup).Should().Be(1, "nothing triggered, so nobody got priority");
        table.Bob.LifeTotal.Should().Be(
            at is StepStateType.CombatDamage or StepStateType.EndOfCombat or StepStateType.PostCombatMain or StepStateType.End ? 14 : 20);
    }

    // CR 725.1b, 704.5e, 707.10: the original is exiled once, and its copy ceases to exist.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellAndItsCopyBelowItNeverResolve(int seats)
    {
        var table = Table(seats,
            new Seat(Hand: ["Lava Spike", "Reverberate"], Battlefield: ["Mountain", "Mountain", "Mountain"]),
            new Seat(Hand: ["Time Stop"], Battlefield: SixIslands));
        using var facade = table.Facade;
        var spike = table.In(table.Alice, ZoneType.Hand, "Lava Spike");
        var fork = table.In(table.Alice, ZoneType.Hand, "Reverberate");
        var stop = table.In(table.Bob, ZoneType.Hand, "Time Stop");
        var steps = Steps(table);

        await table.RunAsync(
            _ => !table.IsMain ? null
                : spike.Zone == ZoneType.Hand && table.StackCount == 0 ? LiveTable.Cast(spike)
                : fork.Zone == ZoneType.Hand && table.StackCount == 1 ? LiveTable.Cast(fork) : null,
            p => p.PlayerId == table.Bob.Id && fork.Zone == ZoneType.Graveyard && table.StackCount == 2 && stop.Zone == ZoneType.Hand
                ? LiveTable.Cast(stop) : null);

        table.Problems.Should().BeEmpty();
        table.Bob.LifeTotal.Should().Be(20);
        table.Alice.Zones.Exile.GetCards().Should().Equal(spike);
        table.Bob.Zones.Exile.GetCards().Should().Equal(stop);
        steps[^2..].Should().Equal(StepStateType.PreCombatMain, StepStateType.Cleanup);
        facade.GetState().Stack.Should().BeEmpty();
    }

    // CR 725.1b: the copy resolves first and exiles the spell it was copied from.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfItEndsTheTurnAndExilesTheOriginal(int seats)
    {
        var table = Table(seats,
            new Seat(Hand: ["Reverberate"], Battlefield: ["Mountain", "Mountain"]),
            new Seat(Hand: ["Time Stop"], Battlefield: SixIslands));
        using var facade = table.Facade;
        var fork = table.In(table.Alice, ZoneType.Hand, "Reverberate");
        var stop = table.In(table.Bob, ZoneType.Hand, "Time Stop");
        var steps = Steps(table);

        await table.RunAsync(
            _ => fork.Zone == ZoneType.Hand && table.StackCount == 1 ? LiveTable.Cast(fork) : null,
            p => p.PlayerId == table.Bob.Id && facade.CurrentPhase == StepStateType.Upkeep && stop.Zone == ZoneType.Hand
                ? LiveTable.Cast(stop) : null);

        table.Problems.Should().BeEmpty();
        stop.Zone.Should().Be(ZoneType.Exile);
        fork.Zone.Should().Be(ZoneType.Graveyard);
        steps.Should().Equal(StepStateType.Untap, StepStateType.Upkeep, StepStateType.Cleanup);
    }

    // CR 104.3a, 800.4a: the caster leaves with the spell, and the turn goes on.
    [Fact]
    public async Task ItsCasterConcedingInResponseEndsNothing()
    {
        var table = Table(4, new Seat(), new Seat(Hand: ["Time Stop"], Battlefield: SixIslands));
        using var facade = table.Facade;
        var stop = table.In(table.Bob, ZoneType.Hand, "Time Stop");
        var steps = Steps(table);
        Task? leaving = null;

        // The prompt he leaves at is withdrawn and asked again.
        table.CancelPrompt = _ =>
        {
            if (table.StackCount != 1 || leaving is not null) return false;
            leaving = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(_ => null,
            p => p.PlayerId == table.Bob.Id && table.IsMain && stop.Zone == ZoneType.Hand ? LiveTable.Cast(stop) : null);

        table.Problems.Should().BeEmpty();
        await leaving!.WaitAsync(HangGuard.Bound);
        table.Bob.HasLost.Should().BeTrue();
        steps.Should().Contain([StepStateType.PostCombatMain, StepStateType.End]);
    }

    /// <summary>Who concedes while Bob is asked whether to end the combat.</summary>
    [Theory]
    [InlineData("Bob")]
    [InlineData("Alice")]
    [InlineData("Carol")]
    public async Task APlayerConcedingAtTheOfferLeavesAGameThatGoesOn(string who)
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: ["Hill Giant", "Grizzly Bears"]),
            new Seat(Hand: ["Merciful Mandate"], Battlefield: ["Plains", "Plains"]), new Seat(), new Seat());
        using var facade = table.Facade;
        var mandate = table.In(table.Bob, ZoneType.Hand, "Merciful Mandate");
        var giant = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var dan = facade.Seats[3];
        table.AttackAnswer = _ => facade.ActivePlayerId != table.Alice.Id ? null : new DeclareAttackersCommand(
            [new(giant.InstanceId, table.Bob.Id), new(bears.InstanceId, dan.Id)]);
        var steps = Steps(table);
        Task? leaving = null;
        var asked = new List<Guid>();
        table.CancelPrompt = p =>
        {
            if (p.ChoiceView?.Kind != "YesNo" && !p.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))) return false;
            asked.Add(p.PlayerId);
            if (leaving is not null) return false;
            leaving = facade.ConcedeAsync(facade.Seats.Single(s => s.Name == who).Id);
            // The leaver's own question is withdrawn; anyone else's is asked again or still stands.
            return who == "Bob";
        };

        await table.RunAsync(_ => null, p => p.PlayerId == table.Bob.Id && facade.CurrentPhase == StepStateType.DeclareBlockers
            && mandate.Zone == ZoneType.Hand && table.StackCount == 0 ? LiveTable.Cast(mandate) : null);

        table.Problems.Should().BeEmpty();
        await leaving!.WaitAsync(HangGuard.Bound);
        asked.Should().OnlyContain(id => id == table.Bob.Id, "the spell's controller is asked, not the active player");
        dan.LifeTotal.Should().Be(who == "Bob" ? 18 : 20);
        steps.Contains(StepStateType.CombatDamage).Should().Be(who == "Bob");
        facade.GetState().Stack.Should().BeEmpty();
    }

    // CR 702.41a, 601.2f: {12} less {1} for each artifact its caster controls, down to {U}{U}; the others' do not count.
    [Theory]
    [InlineData(2, 12, true)]
    [InlineData(4, 12, true)]
    [InlineData(2, 11, false)]
    public async Task BlinkmothInfusionCostsLessForItsCastersArtifacts(int seats, int artifacts, bool castable)
    {
        var table = Table(seats,
            new Seat(Hand: ["Blinkmoth Infusion"], Battlefield: ["Island", "Island", .. Enumerable.Repeat("Ornithopter", artifacts)]),
            new Seat(Battlefield: ["Ornithopter", "Grizzly Bears"]));
        using var facade = table.Facade;
        var infusion = table.In(table.Alice, ZoneType.Hand, "Blinkmoth Infusion");
        var mine = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.Name == "Ornithopter").ToList();
        var theirs = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Ornithopter");
        var bears = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        bool? offered = null;

        await table.RunAsync(p =>
        {
            if (!table.IsMain || offered is not null) return null;
            foreach (var permanent in mine) permanent.Tap();
            theirs.Tap();
            bears.Tap();
            offered = p.LegalActions!.CastableCardIds.Contains(infusion.InstanceId);
            return offered == true ? LiveTable.Cast(infusion) : null;
        });

        table.Problems.Should().BeEmpty();
        offered.Should().Be(castable);
        mine.Should().OnlyContain(p => p.IsTapped != castable);
        theirs.IsTapped.Should().Be(!castable, "every player's artifacts are untapped");
        bears.IsTapped.Should().BeTrue();
        infusion.Zone.Should().Be(castable ? ZoneType.Graveyard : ZoneType.Hand);
    }
}
