using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 701.21a - a player can sacrifice only a permanent they control. "Sacrifice it" is said to the player who
/// controls the ability (CR 109.5, 603.3a), so a permanent another player took before the ability resolves stays
/// where it is; taken back in time, it is sacrificed. One game for each shape of "sacrifice", at two and four seats.
/// </summary>
public sealed class SacrificeOnlyWhatYouControlInAGameTests
{
    private static readonly string[] Deck = ["Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"];

    private static TestGame Seats(int seats) => seats == 2
        ? new(new(Deck: Deck), new(Deck: Deck))
        : new(new(Deck: Deck), new(Deck: Deck), new(Deck: Deck), dave: new(Deck: Deck));

    /// <summary>As the ability of <paramref name="source"/> triggers, Bob takes <paramref name="victim"/>;
    /// with <paramref name="takenBack"/> Alice has it again before the ability resolves.</summary>
    private static void TakeInResponse(TestGame t, Func<ICard?> source, Func<Card> victim, bool takenBack)
    {
        var taken = false;
        t.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (taken || !ReferenceEquals(e.Ability.Source, source())) return;
            taken = true;
            victim().ChangeController(t.Bob);
            if (takenBack) victim().ChangeController(t.Alice);
        });
    }

    private static void Stayed(TestGame t, Card card, bool takenBack)
    {
        if (takenBack) card.Zone.Should().Be(ZoneType.Graveyard);
        else
        {
            card.Zone.Should().Be(ZoneType.Battlefield, "Alice can't sacrifice what Bob controls");
            card.Controller.Should().BeSameAs(t.Bob);
        }
    }

    [Theory, InlineData(2, false), InlineData(2, true), InlineData(4, false), InlineData(4, true)]
    public async Task Evoke_SacrificesOnlyWhatItsControllerStillControls(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        var drifter = t.Place(t.Alice, "Mulldrifter", ZoneType.Hand);
        t.SetTurn(t.Alice);
        t.AddMana(t.Alice, "2U");
        var fired = 0;
        t.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            // Both entry triggers are Alice's; the card changes hands once both are waiting.
            if (!ReferenceEquals(e.Ability.Source, drifter) || ++fired != 2) return;
            drifter.ChangeController(t.Bob);
            if (takenBack) drifter.ChangeController(t.Alice);
        });
        (await t.ActAsync(t.Alice, new PriorityAction.CastSpell(drifter, [],
            AlternativeCost: new EvokeAlternativeCost(ManaCost.Parse("2U"))))).Should().BeTrue();
        await t.ResolveAsync();

        fired.Should().Be(2);
        Stayed(t, drifter, takenBack);
    }

    /// <summary>"When this land enters, sacrifice it unless you pay {1}."</summary>
    [Theory]
    [InlineData("Rupture Spire", 2, false), InlineData("Rupture Spire", 4, true)]
    [InlineData("Transguild Promenade", 4, false), InlineData("Transguild Promenade", 2, true)]
    public async Task SacrificeUnlessYouPay(string name, int seats, bool takenBack)
    {
        using var t = Seats(seats);
        Card land = null!;
        TakeInResponse(t, () => land, () => land, takenBack);
        land = (Card)t.Game.CreateCard(t.Alice, name);
        t.Enter(t.Alice, land);
        await t.ResolveAsync();
        Stayed(t, land, takenBack);
    }

    /// <summary>"At the beginning of the end step, sacrifice this creature."</summary>
    [Theory]
    [InlineData("Ball Lightning", 2, false), InlineData("Ball Lightning", 4, true)]
    [InlineData("Spark Elemental", 4, false), InlineData("Lightning Skelemental", 2, false)]
    public async Task SacrificeThisAtTheEndStep(string name, int seats, bool takenBack)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        var creature = t.Place(t.Alice, name);
        TakeInResponse(t, () => creature, () => creature, takenBack);
        await t.BeginStepAsync(StepStateType.End);
        Stayed(t, creature, takenBack);
    }

    /// <summary>A delayed "sacrifice it" (CR 603.7d): Sneak Attack puts a creature onto the battlefield and
    /// says to sacrifice it at the next end step.</summary>
    [Theory, InlineData(2, false), InlineData(2, true), InlineData(4, false), InlineData(4, true)]
    public async Task DelayedSacrificeIt_SneakAttack(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        var giant = t.Place(t.Alice, "Hill Giant", ZoneType.Hand);
        var sneak = t.Place(t.Alice, "Sneak Attack");
        t.Script(t.Alice).QueueYesNo(true);
        t.Script(t.Alice).QueueTargets([giant]);
        t.AddMana(t.Alice, "R");
        (await t.ActivateAsync(t.Alice, sneak.Abilities.OfType<IActivatedAbility>().First())).Should().BeTrue();
        await t.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Battlefield);
        giant.ChangeController(t.Bob);
        if (takenBack) giant.ChangeController(t.Alice);
        var sacrificed = t.Record<PermanentSacrificedEvent>();
        await t.BeginStepAsync(StepStateType.End);
        Stayed(t, giant, takenBack);
        sacrificed.Should().HaveCount(takenBack ? 1 : 0);
    }
}
