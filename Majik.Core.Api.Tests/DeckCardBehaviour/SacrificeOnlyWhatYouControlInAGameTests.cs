using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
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
[WholeCards.OwnCardRows("Changes control after each kind of sacrifice trigger and checks which permanents may be sacrificed.")]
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
            AlternativeCost: PrintedAlternativeCost.For(drifter.PrintedTurnPrice!)))).Should().BeTrue();
        await t.ResolveAsync();

        fired.Should().Be(2);
        // CR 702.74a — "its controller sacrifices it": whoever that is as the trigger resolves.
        drifter.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>"When this land enters, sacrifice it unless you pay {1}."</summary>
    [Theory]
    [InlineData("Rupture Spire", 2, false), InlineData("Rupture Spire", 4, true)]
    [InlineData("Transguild Promenade", 4, false), InlineData("Transguild Promenade", 2, true)]
    [InlineData("Gateway Plaza", 2, false)]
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

    [Theory, InlineData(2, false), InlineData(4, true)]
    public async Task PhantasmalBear_BecomesATarget(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        var bear = t.Place(t.Alice, "Phantasmal Bear");
        TakeInResponse(t, () => bear, () => bear, takenBack);
        var growth = t.Place(t.Alice, "Giant Growth", ZoneType.Hand);
        t.AddMana(t.Alice, "G");
        (await t.CastAsync(t.Alice, growth, bear)).Should().BeTrue();
        await t.ResolveAsync();
        Stayed(t, bear, takenBack);
    }

    /// <summary>"Sacrifice it unless it escaped" and "sacrifice this creature" after an opponent took the damage.</summary>
    [Theory, InlineData(2, false), InlineData(4, true)]
    public async Task VexingDevil_AnOpponentTakesTheDamage(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        Card devil = null!;
        TakeInResponse(t, () => devil, () => devil, takenBack);
        foreach (var opponent in t.Players.Where(p => p != t.Alice)) t.Script(opponent).QueueYesNo(true);
        devil = (Card)t.Game.CreateCard(t.Alice, "Vexing Devil");
        t.Enter(t.Alice, devil);
        await t.ResolveAsync();
        // Bob controls the Devil, not the ability: a player who takes the damage is one of Alice's opponents.
        Stayed(t, devil, takenBack);
    }

    [Theory, InlineData(2, false), InlineData(4, true)]
    public async Task SolitaryConfinement_AtTheUpkeepWithNoCards(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice, StepStateType.Upkeep);
        var confinement = t.Place(t.Alice, "Solitary Confinement");
        TakeInResponse(t, () => confinement, () => confinement, takenBack);
        await t.BeginStepAsync(StepStateType.Upkeep);
        Stayed(t, confinement, takenBack);
    }

    /// <summary>Kiki-Jiki's token: "sacrifice it at the beginning of the next end step".</summary>
    [Theory, InlineData(2, false), InlineData(2, true), InlineData(4, false)]
    public async Task KikiJikisToken_IsSacrificedOnlyByWhoMadeIt(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        var kiki = (Permanent)t.Place(t.Alice, "Kiki-Jiki, Mirror Breaker");
        kiki.ClearSummoningSickness();
        var bears = t.Place(t.Alice, "Grizzly Bears");
        (await t.ActivateAsync(t.Alice, kiki.Abilities.OfType<IActivatedAbility>().First(), bears)).Should().BeTrue();
        await t.ResolveAsync();
        var token = (Card)t.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Grizzly Bears" && c != bears);
        token.ChangeController(t.Bob);
        if (takenBack) token.ChangeController(t.Alice);
        await t.BeginStepAsync(StepStateType.End);
        if (takenBack) token.Zone.Should().NotBe(ZoneType.Battlefield);
        else token.Controller.Should().BeSameAs(t.Bob);
        t.Bob.Zones.Battlefield.GetCards().Contains(token).Should().Be(!takenBack);
    }

    /// <summary>"When Kroxa enters, sacrifice it unless it escaped": taken once both entry triggers wait.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task Kroxa_NotEscaped_StaysWithItsTaker(int seats)
    {
        using var t = Seats(seats);
        var kroxa = (Card)t.Game.CreateCard(t.Alice, "Kroxa, Titan of Death's Hunger");
        var fired = 0;
        t.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, kroxa) && ++fired == 2) kroxa.ChangeController(t.Bob);
        });
        t.Enter(t.Alice, kroxa);
        await t.ResolveAsync();
        fired.Should().Be(2);
        Stayed(t, kroxa, takenBack: false);
    }

    // ── A new object may be chosen (CR 400.7) ──────────────────────────

    /// <summary>"Each player sacrifices a creature or planeswalker": the ability names no object. A Plaguecrafter that
    /// left and came back is a new object. Its own ability takes each player's first creature; then the first
    /// ability has Alice sacrifice the only one she has left, that new Plaguecrafter.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task APlayerMayChooseTheAbilitysSource_ThoughItIsANewObject(int seats)
    {
        using var t = Seats(seats);
        var crafter = t.Enter(t.Alice, "Plaguecrafter");
        var bears = t.Place(t.Alice, "Grizzly Bears");
        t.Script(t.Alice).QueueFromBattlefield(bears);
        var theirs = t.Players.Where(p => p != t.Alice)
            .SelectMany(p => new[] { t.Place(p, "Grizzly Bears"), t.Place(p, "Hill Giant") }).ToList();
        BlinkInResponse(t, crafter);
        var sacrificed = t.Record<PermanentSacrificedEvent>();
        var hands = t.Players.Sum(p => p.Zones.Hand.GetCards().Count());

        await t.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        crafter.Zone.Should().Be(ZoneType.Graveyard, "Alice had nothing else to sacrifice");
        theirs.Should().OnlyContain(creature => creature.Zone == ZoneType.Graveyard);
        sacrificed.Should().HaveCount(2 * seats);
        t.Players.Sum(p => p.Zones.Hand.GetCards().Count()).Should().Be(hands);
    }

    /// <summary>"You may sacrifice a nonland permanent. When you do, …": the returned Felothar may be it.</summary>
    [Fact]
    public async Task YouMaySacrificeAPermanent_MayBeTheReturnedSource()
    {
        using var t = Seats(2);
        var felothar = t.Enter(t.Alice, "Felothar, Dawn of the Abzan");
        BlinkInResponse(t, felothar);
        t.Script(t.Alice).QueueYesNo(false); // the new object's own ability resolves first
        t.Script(t.Alice).QueueYesNo(true);
        t.Script(t.Alice).QueueYesNo(true); // asked again as it is carried out
        await t.ResolveAsync();
        felothar.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>"When Emrakul leaves the battlefield, sacrifice all creatures you control": all of them, the new
    /// object that card has become included.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task AllCreaturesYouControl_IncludesTheAbilitysReturnedSource(int seats)
    {
        using var t = Seats(seats);
        var emrakul = t.Place(t.Alice, "Emrakul, the World Anew");
        var bears = t.Place(t.Alice, "Grizzly Bears");
        BlinkInResponse(t, emrakul);
        await t.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Graveyard);
        emrakul.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>"Sacrifice it" is that object: one that left and came back stays.</summary>
    [Theory, InlineData("Ball Lightning"), InlineData("Spark Elemental")]
    public async Task SacrificeIt_IsNotTheNewObject(string name)
    {
        using var t = Seats(2);
        t.SetTurn(t.Alice);
        var creature = t.Place(t.Alice, name);
        var blinked = false;
        t.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (blinked || !ReferenceEquals(e.Ability.Source, creature)) return;
            blinked = true;
            BlinkInResponse(t, creature);
        });
        await t.BeginStepAsync(StepStateType.End);
        blinked.Should().BeTrue();
        creature.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static void BlinkInResponse(TestGame t, Card card)
    {
        t.Leave(card, ZoneType.Exile);
        t.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, t.Alice);
    }

    // ── Cards whose delayed or targeted "sacrifice it" is their own code ───

    private static async Task TakenBeforeTheEndStep(TestGame t, Card card, bool takenBack)
    {
        card.Zone.Should().Be(ZoneType.Battlefield);
        card.Controller.Should().BeSameAs(t.Alice);
        card.ChangeController(t.Bob);
        if (takenBack) card.ChangeController(t.Alice);
        var sacrificed = t.Record<PermanentSacrificedEvent>();
        await t.BeginStepAsync(StepStateType.End);
        sacrificed.Count(e => ReferenceEquals(e.SacrificedCard, card)).Should().Be(takenBack ? 1 : 0);
        if (!takenBack) Stayed(t, card, takenBack);
        else card.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    [Theory, InlineData(2, false), InlineData(4, true)]
    public async Task PhantasmalImage_BecomesATarget(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        // CR 707.9a: the targeting trigger is added by the copy exception.
        var donor = t.Place(t.Bob, "Hill Giant");
        t.Script(t.Alice).QueueFromPile(donor);
        var image = (Permanent)await t.EnterAsync(t.Alice, "Phantasmal Image");
        image.GetEffectiveName().Should().Be("Hill Giant");
        TakeInResponse(t, () => image, () => image, takenBack);
        var growth = t.Place(t.Alice, "Giant Growth", ZoneType.Hand);
        t.AddMana(t.Alice, "G");
        (await t.CastAsync(t.Alice, growth, image)).Should().BeTrue();
        await t.ResolveAsync();
        Stayed(t, image, takenBack);
    }

    [Theory, InlineData(2, false), InlineData(4, true)]
    public async Task EmperorOfBones_SacrificesWhatItReturned(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        var emperor = t.Place(t.Alice, "Emperor of Bones");
        var giant = t.Place(t.Bob, "Hill Giant", ZoneType.Graveyard);
        t.Script(t.Alice).QueueTargets([giant]);
        await t.BeginStepAsync(StepStateType.BeginningOfCombat);
        giant.Zone.Should().Be(ZoneType.Exile);
        t.AddMana(t.Alice, "1B");
        (await t.ActivateAsync(t.Alice, emperor.Abilities.OfType<IActivatedAbility>().First())).Should().BeTrue();
        await t.ResolveAsync();
        await TakenBeforeTheEndStep(t, giant, takenBack);
        if (takenBack) giant.Zone.Should().Be(ZoneType.Exile, "a finality counter exiles it instead (CR 122.1h)");
    }

    [Theory, InlineData(2, false), InlineData(4, true)]
    public async Task FootstepsOfTheGoryo_SacrificesWhatItReturned(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        var giant = t.Place(t.Alice, "Hill Giant", ZoneType.Graveyard);
        var footsteps = t.Place(t.Alice, "Footsteps of the Goryo", ZoneType.Hand);
        t.AddMana(t.Alice, "2B");
        (await t.CastAsync(t.Alice, footsteps, giant)).Should().BeTrue();
        await t.ResolveAsync();
        await TakenBeforeTheEndStep(t, giant, takenBack);
    }

    /// <summary>Bob took one of the tokens: the others are sacrificed. How many there are and when they go is not
    /// this test's subject (the factory's count and step are not the printed ones, and the card is refused).</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task ForceOfRage_SacrificesTheTokensStillControlled(int seats)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        var force = t.Place(t.Alice, "Force of Rage", ZoneType.Hand);
        t.AddMana(t.Alice, "1RR");
        (await t.CastAsync(t.Alice, force)).Should().BeTrue();
        await t.ResolveAsync();
        var tokens = t.Alice.Zones.Battlefield.GetCards().OfType<Card>().ToList();
        tokens.Should().HaveCountGreaterThan(1);
        tokens[0].ChangeController(t.Bob);
        var sacrificed = t.Record<PermanentSacrificedEvent>();
        await t.BeginStepAsync(StepStateType.End);
        t.SetTurn(t.Alice, StepStateType.Untap, turn: 2);
        await t.BeginStepAsync(StepStateType.Upkeep);
        sacrificed.Select(e => e.SacrificedCard).Should().BeEquivalentTo(tokens.Skip(1));
        t.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        Stayed(t, tokens[0], takenBack: false);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task Pull_SacrificesTheCreaturesStillControlled(int seats)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        var giant = t.Place(t.Bob, "Hill Giant", ZoneType.Graveyard);
        var bears = t.Place(t.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var split = t.Place(t.Alice, "Push // Pull", ZoneType.Hand);
        t.AddMana(t.Alice, "4BR");
        t.Script(t.Alice).QueueTargets([giant, bears]);
        (await t.ActAsync(t.Alice, new PriorityAction.CastSpell(split, [],
            AlternativeCost: new SplitCardCastCost(SplitCards.For(split)!, fused: false)))).Should().BeTrue();
        await t.ResolveAsync();
        bears.Controller.Should().BeSameAs(t.Alice);
        await TakenBeforeTheEndStep(t, giant, takenBack: false);
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory, InlineData(2, false), InlineData(4, true)]
    public async Task Blitz_SacrificesItAtTheEndStep(int seats, bool takenBack)
    {
        using var t = Seats(seats);
        t.SetTurn(t.Alice);
        var underdog = (Permanent)t.Place(t.Alice, "Tenacious Underdog", ZoneType.Hand);
        t.AddMana(t.Alice, "2BB");
        (await t.ActAsync(t.Alice, new PriorityAction.CastSpell(underdog, [],
            AlternativeCost: PrintedAlternativeCost.For(underdog.PrintedTurnPrice!)))).Should().BeTrue();
        await t.ResolveAsync();
        await TakenBeforeTheEndStep(t, underdog, takenBack);
    }
}
