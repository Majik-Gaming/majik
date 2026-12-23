using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6546 step A (#6297): "Whenever [another] [permanent] [you control] enters" as the one <see cref="TriggerDef.ObjectEnters"/>
/// record, each case a real game through <see cref="TestGame"/>: once for each permanent that enters (CR 603.2c), the permanent
/// matched on the battlefield after the move with the effects that apply to it (CR 603.6a), "you" the ability's controller as it
/// triggers (CR 603.3a), and one trigger for "one or more" however many enter together.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "the family's own proof is TriggeredLineProofTests; these are the adversarial cases of the plan's test list")]
public sealed class ObjectEntersInAGameTests
{
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);

    private static EffectDef Clown() => EffectDef.Pump(new Affected.ThisObject(), new QuantityDef.Fixed(2), new QuantityDef.Fixed(0));

    /// <summary>A 2/2 with the one ability, on the battlefield for <paramref name="owner"/> since an earlier turn.</summary>
    private static Permanent Source(TestGame game, Player owner, TriggerDef.ObjectEnters when, string name = "Fixture Source")
    {
        var definition = CardDefinition.Creature(name, "", 2, 2).WithAbility(new TriggeredAbilityDef(when, Clown())).Build();
        var source = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition, owner));
        source.ClearSummoningSickness();
        return source;
    }

    private static TriggerDef.ObjectEnters AnotherYours(ObjectFilter? what = null) =>
        new(TriggerPlayer.You, what ?? Creature, Another: true);

    private static int Power(Permanent p) => p.GetEffectivePower();

    // Plan test 1: Vicious Clown's line. CR 603.6a, 603.2c.
    [Fact]
    public async Task AnotherCreatureYouControl_TriggersOncePerCreature_NotForTheSourceOrForAnOpponent()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, AnotherYours());

        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Power(source).Should().Be(4, "Grizzly Bears is another creature you control");

        game.Enter(game.Alice, "Hill Giant");
        await game.ResolveAsync();
        Power(source).Should().Be(6, "each creature that enters triggers once");

        game.Enter(game.Bob, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(0, "an opponent's creature is not one you control");

        game.Enter(game.Alice, "Forest");
        game.Services.Triggers.PendingCount.Should().Be(0, "a land is no creature");
    }

    [Fact]
    public async Task Another_ExcludesTheSource_ButOrSelfTriggersForItsOwnEntry_WhateverTheFilterSays()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardSubtype.Dragon),
                Another: true, OrSelf: true, PrintedReference: "this creature"), Clown())).Build();
        var source = (Permanent)game.Enter(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));

        game.Services.Triggers.PendingCount.Should().Be(1, "this creature is not a Dragon, and its own entry triggers it");
        await game.ResolveAsync();
        Power(source).Should().Be(4);

        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(0, "another creature that is no Dragon");
        game.Enter(game.Alice, "Shivan Dragon");
        game.Services.Triggers.PendingCount.Should().Be(1, "another Dragon you control");
    }

    [Fact]
    public async Task TheSourceEnteringAsAnotherCreature_DoesNotTriggerItself()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 2).WithAbility(new TriggeredAbilityDef(AnotherYours(), Clown())).Build();
        var source = (Permanent)game.Enter(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));

        game.Services.Triggers.PendingCount.Should().Be(0, "\"another\" leaves the source out (CR 603.2)");
        await game.ResolveAsync();
        Power(source).Should().Be(2);
    }

    // Plan test 2, 3, 4, 5: the filter is read once, as the permanent enters, through the layers (CR 603.6a, 613.4).
    [Fact]
    public void APowerBoundIsJudgedWithTheLayersAtEntry()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, AnotherYours(Creature & ObjectFilter.PowerAtMost(2)));

        game.Enter(game.Alice, "Silvercoat Lion");
        game.Services.Triggers.PendingCount.Should().Be(1, "a 2/2 with nothing beside it has power 2");
        game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(0));
        game.Services.Triggers.PendingCount.Should().Be(0, "the first firing is withdrawn");

        game.Place(game.Alice, "Honor of the Pure");
        Power((Permanent)game.Place(game.Alice, "Silvercoat Lion")).Should().Be(3, "the anthem is in effect");
        var second = (Permanent)game.Enter(game.Alice, "Silvercoat Lion");

        Power(second).Should().Be(3, "Honor of the Pure gives white creatures you control +1/+1");
        game.Services.Triggers.PendingCount.Should().Be(0, "beside the anthem the second 2/2 has power 3 as it enters (CR 613.4)");
        source.Should().NotBeNull();
    }

    [Fact]
    public async Task AnEntryWithACounter_IsMatchedWithTheCounter()
    {
        using var game = new TestGame();
        Source(game, game.Alice, AnotherYours(Creature & ObjectFilter.PowerAtLeast(1)));

        game.Enter(game.Alice, "Star Pupil");

        game.Services.Triggers.PendingCount.Should().Be(1, "the counter it enters with is part of its entry (CR 614.12): it has power 1");
        await game.ResolveAsync();
    }

    [Fact]
    public async Task APermanentThatShrinksOrLeavesBeforeResolution_StillResolvesTheAbility()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, AnotherYours(Creature & ObjectFilter.PowerAtLeast(4)));

        var wurm = game.Enter(game.Alice, "Craw Wurm");
        game.Services.Triggers.PendingCount.Should().Be(1);
        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Power(source).Should().Be(4, "the filter is not an intervening if (CR 603.4): it is not tested again as the ability resolves");
    }

    [Fact]
    public async Task APowerBoundIsNotRetestedWhenTheEntrantIsPumpedLater()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, AnotherYours(Creature & ObjectFilter.PowerAtLeast(4)));

        var bears = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(0);
        using (game.Game.EnterScope()) bears.Counters.Add(CounterType.PlusOnePlusOne, 2);
        await game.ResolveAsync();

        Power(source).Should().Be(2, "a 2/2 pumped to 4/4 afterwards did not enter as a 4-power creature (CR 603.6a)");
    }

    // Plan test 6, CR 208.3: a noncreature has no power.
    [Fact]
    public void ANoncreatureVehicle_HasNoPower_SoItDoesNotMatchAPowerBound()
    {
        using var game = new TestGame();
        Source(game, game.Alice, new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Any & ObjectFilter.PowerAtLeast(1), Another: true));

        game.Enter(game.Alice, "Smuggler's Copter");

        game.Services.Triggers.PendingCount.Should().Be(0, "an uncrewed Vehicle is no creature, so it has no power (CR 208.3)");
    }

    // Plan test 8: the source and two creatures enter together. CR 603.2c, 603.6a.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    public void TheSourceAndTwoCreaturesEnteringTogether_TriggerOnceForEachObjectThatMatches(bool orSelf, int expected)
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, Creature, Another: true,
                OrSelf: orSelf, PrintedReference: orSelf ? "this creature" : null), Clown())).Build();
        var source = (Card)DefinitionBuild.Build(definition, game.Alice);
        var one = (Card)game.Game.CreateCard(game.Alice, "Grizzly Bears");
        var two = (Card)game.Game.CreateCard(game.Alice, "Hill Giant");
        foreach (var card in new[] { source, one, two }) game.Place(game.Alice, card, ZoneType.Hand);

        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
            foreach (var card in new[] { source, one, two })
                game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

        game.Services.Triggers.PendingCount.Should().Be(expected,
            orSelf ? "this creature or another: itself and the two others" : "another: the two others, not the source");
    }

    // Plan test 10, 11: one for each, or one for the event. CR 603.2c.
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public void ThreeTokensEnteringAtOnce_TriggerOnceEach_ButOneOrMoreTriggersOnce(bool oneOrMore, int expected)
    {
        using var game = new TestGame();
        Source(game, game.Alice, new TriggerDef.ObjectEnters(TriggerPlayer.You, Creature, OneOrMore: oneOrMore));
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(0);

        TokenFactory.CreateCopies(bears, game.Alice, 3, game.Services.Zones);

        game.Services.Triggers.PendingCount.Should().Be(expected);
    }

    [Fact]
    public void OneOrMore_CountsOnlyTheObjectsOfItsOwnController_WhenTheyEnterInOneEvent()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, new TriggerDef.ObjectEnters(TriggerPlayer.You, Creature, OneOrMore: true));
        var mine = (Card)game.Game.CreateCard(game.Alice, "Grizzly Bears");
        var theirs = (Card)game.Game.CreateCard(game.Bob, "Hill Giant");
        game.Place(game.Alice, mine, ZoneType.Hand);
        game.Place(game.Bob, theirs, ZoneType.Hand);

        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            game.Services.Zones.MoveCard(mine, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            game.Services.Zones.MoveCard(theirs, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        }

        game.Services.Triggers.PendingCount.Should().Be(1, "one trigger for the creature of yours; the opponent's is not one you control");
        source.Should().NotBeNull();
    }

    // Plan test 12: Warleader's Call, stolen. CR 603.3a. The new controller's creature triggers it, the former controller's does not.
    [Fact]
    public async Task AStolenWarleadersCall_IsTheNewControllersAbility()
    {
        using var game = new TestGame();
        var call = (Permanent)game.Place(game.Alice, "Warleader's Call");
        game.Services.Effects.Register(ControlEffects.Gain(call, game.Bob));
        var aliceLife = game.Alice.LifeTotal;
        var bobLife = game.Bob.LifeTotal;

        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(0, "the former controller's creature is not one its controller controls (CR 603.3a)");

        game.Enter(game.Bob, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(1, "the new controller's creature triggers the ability");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(aliceLife - 1, "Bob controls the ability, so Alice is the opponent it damages");
        game.Bob.LifeTotal.Should().Be(bobLife);
    }

    // Plan test 13: a creature that changes controller does not enter. CR 603.6a, 110.2.
    [Fact]
    public void ACreatureThatChangesController_DidNotEnter()
    {
        using var game = new TestGame();
        Source(game, game.Alice, AnotherYours());
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        game.Services.Effects.Register(ControlEffects.Gain(bears, game.Alice));

        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    // Plan test 14: a blinked creature is a new object and triggers again. CR 400.7.
    [Fact]
    public async Task ABlinkedCreature_EntersAgain_AndTriggersAgain()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, AnotherYours());
        var bears = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();

        game.Leave(bears, ZoneType.Exile);
        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();

        Power(source).Should().Be(6);
    }

    // Plan test 16: three seats, "an opponent controls". CR 102.3.
    [Fact]
    public async Task AnOpponentControls_TriggersForEachOpponentsCreature_AtThreeSeats()
    {
        using var game = new TestGame(new TestSeat(), new TestSeat(), new TestSeat());
        var source = Source(game, game.Alice, new TriggerDef.ObjectEnters(TriggerPlayer.AnOpponent, Creature));

        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(0, "your own creature is not an opponent's");
        game.Enter(game.Bob, "Grizzly Bears");
        game.Enter(game.Carol, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(2, "each opponent's creature triggers once");
        await game.ResolveAsync();
        Power(source).Should().Be(6);
    }

    [Fact]
    public async Task AnyPlayer_TriggersForEveryPlayersCreature()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, new TriggerDef.ObjectEnters(TriggerPlayer.APlayer, Creature));

        game.Enter(game.Alice, "Grizzly Bears");
        game.Enter(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();

        Power(source).Should().Be(6, "a creature enters under any player's control");
    }

    // Plan test 18: a copy of the source triggers for its own controller. CR 707.2, 603.3a.
    [Fact]
    public async Task ATokenCopyOfTheSource_TriggersForItsOwnControllersCreatures()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, AnotherYours());
        var mark = game.Services.Triggers.PendingCount;
        var copy = TokenFactory.CreateCopies(source, game.Bob, 1, game.Services.Zones).Single();
        game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(mark));

        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(1, "the original's controller; the copy is Bob's");
        await game.ResolveAsync();
        Power(source).Should().Be(4);
        Power(copy).Should().Be(2);

        game.Enter(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        Power(copy).Should().Be(4, "Bob's creature enters under the copy's controller");
        Power(source).Should().Be(4);
    }

    // Plan test 19: the source leaves in answer to its trigger. CR 400.7, 608.2h.
    [Fact]
    public async Task TheSourceLeavingWithTheAbilityWaiting_ResolvesWithNothingToChange()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, AnotherYours());
        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(1);

        game.Leave(source, ZoneType.Exile);
        var resolve = async () => await game.ResolveAsync();

        await resolve.Should().NotThrowAsync();
    }

    // CR 400.7: it returns before its ability resolves. It is a new object: the old firing changes nothing, and as "another"
    // it does not trigger itself.
    [Fact]
    public async Task TheSourceLeavingAndReturning_IsAnotherObject_AndDoesNotTriggerItself()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, AnotherYours());
        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(1);

        game.Leave(source, ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        game.Services.Triggers.PendingCount.Should().Be(1, "its own return is not another creature's entry");
        await game.ResolveAsync();
        Power(source).Should().Be(2, "the firing is of the object that left");

        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Power(source).Should().Be(4, "the new object watches from now on");
    }

    // Plan test 7, CR 708.2: a face-down permanent enters as a 2/2 with no name and no subtype.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task AFaceDownDragon_EntersAsA22WithNoSubtype(bool byPower, int expected)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Shivan Dragon", "Forest", "Forest"]));
        var source = Source(game, game.Alice, AnotherYours(byPower ? Creature & ObjectFilter.PowerAtMost(2) : ObjectFilter.Is(CardSubtype.Dragon)));
        var memnite = game.Place(game.Alice, "Memnite");
        var shift = game.Place(game.Alice, "Reality Shift", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        (await game.CastAsync(game.Alice, shift, memnite)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsFaceDown).Should().ContainSingle();
        Power(source).Should().Be(2 + 2 * expected);
    }

    // Plan test 15, CR 614.6: an entry replaced by exile never happened.
    [Fact]
    public async Task AnEntryReplacedByExile_TriggersNothing()
    {
        using var game = new TestGame();
        Source(game, game.Alice, AnotherYours());
        await ScenarioKit.PutReplacement(game, game.Bob, "Containment Priest");

        var bears = game.Enter(game.Alice, "Grizzly Bears");

        bears.Zone.Should().Be(ZoneType.Exile);
        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    // CR 614.1a, 603.2c: twice as many tokens are twice as many entries, in one event.
    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 1)]
    public async Task TwiceAsManyTokens_TriggerOnceEach_ButOneOrMoreOnce(bool oneOrMore, int firings)
    {
        using var game = new TestGame(new TestSeat(), new TestSeat(), new TestSeat());
        var source = Source(game, game.Alice, new TriggerDef.ObjectEnters(TriggerPlayer.You, Creature, Another: !oneOrMore, OneOrMore: oneOrMore));
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");

        // "Create a number of tokens equal to the number of opponents you have": two, doubled.
        game.Enter(game.Alice, "Glory to the Empire!");
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsToken).Should().Be(4);
        Power(source).Should().Be(2 + 2 * firings);
    }

    // CR 614.1c, 603.6a: it enters tapped, and it enters.
    [Fact]
    public async Task AnEntryMadeTapped_StillTriggers()
    {
        using var game = new TestGame();
        Source(game, game.Alice, AnotherYours());
        await ScenarioKit.PutReplacement(game, game.Bob, "Thalia, Heretic Cathar");

        var bears = (Permanent)game.Enter(game.Alice, "Grizzly Bears");

        bears.IsTapped.Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(1);
    }

    // Plan test 17, CR 800.4a: the ability of a player who leaves goes with them, and the others play on.
    [Fact]
    public async Task TheControllerConcedingWithTheTriggerWaiting_TakesItAlong()
    {
        using var game = new TestGame(new TestSeat(), new TestSeat(), new TestSeat());
        Source(game, game.Alice, AnotherYours());
        var bobs = Source(game, game.Bob, AnotherYours());
        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(1);

        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, Majik.Core.Game.LeaveReason.Conceded);

        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Enter(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        Power(bobs).Should().Be(4);
    }

    // Plan test 18, CR 707.2: a permanent that becomes a copy has the ability, for its own controller, with itself as the source.
    [Fact]
    public async Task APermanentThatBecomesACopy_TriggersForItsOwnController()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, AnotherYours());
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            CopyEffects.RegisterCopy(game.Services.Effects, bears, source);
            game.Services.Effects.SyncAbilityGrants();
        }

        game.Enter(game.Bob, "Hill Giant");
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();

        Power(bears).Should().Be(4);
        Power(source).Should().Be(2, "Bob's creature is not one Alice controls");
    }

    // CR 603.6a, 613.1f: the keyword is read as the permanent is on the battlefield, with what gives it one.
    [Fact]
    public void AKeywordGivenByAnEffect_CountsAtEntry()
    {
        using var game = new TestGame();
        Source(game, game.Alice, AnotherYours(Creature & ObjectFilter.HasKeyword("Haste")));
        game.Enter(game.Alice, "Mons's Goblin Raiders");
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Enter(game.Alice, "Raging Goblin");
        game.Services.Triggers.PendingCount.Should().Be(1);

        var chieftain = game.Place(game.Alice, "Goblin Chieftain");
        game.Enter(game.Alice, "Mons's Goblin Raiders");
        game.Services.Triggers.PendingCount.Should().Be(2, "Goblin Chieftain gives your other Goblins haste");
        game.Leave(chieftain, ZoneType.Graveyard);
        game.Enter(game.Alice, "Mons's Goblin Raiders");
        game.Services.Triggers.PendingCount.Should().Be(2, "and no longer does");
    }

    // The other helpers of Triggers.cs that name "you" (CR 109.5, 603.3a): on a stolen source, "you" is the new controller.
    [Theory]
    [InlineData("tap")]
    [InlineData("sacrifice")]
    [InlineData("counter")]
    [InlineData("surveil")]
    [InlineData("pay life")]
    public void AHelperThatNamesYou_ReadsTheControllerOfAStolenSource(string what)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var source = (Permanent)game.Place(alice, "Honor of the Pure");
        var alices = (Permanent)game.Place(alice, "Grizzly Bears");
        var bobs = (Permanent)game.Place(bob, "Grizzly Bears");
        // For each helper: what happens for Alice's "you", and the same for Bob's.
        (ITriggerCondition When, GameEvent ForAlice, GameEvent ForBob) row = what switch
        {
            "tap" => (Triggers.OnYouTapCreatureAnOpponentControls(alice),
                new PermanentTappedEvent(bobs, alice),
                new PermanentTappedEvent(alices, bob)),
            "sacrifice" => (Triggers.OnOpponentSacrifices(alice),
                new PermanentSacrificedEvent(bobs, bob, false), new PermanentSacrificedEvent(alices, alice, false)),
            "counter" => (Triggers.OnCounterAddedToPermanentYouControl(alice, CounterType.PlusOnePlusOne),
                new CounterAddedEvent(alices, CounterType.PlusOnePlusOne, 1),
                new CounterAddedEvent(bobs, CounterType.PlusOnePlusOne, 1)),
            "surveil" => (Triggers.OnSurveil(alice),
                new SurveilEvent(alice, 1, []), new SurveilEvent(bob, 1, [])),
            _ => (Triggers.OnLifePaid(alice),
                new LifePaidEvent(alice, 1, true), new LifePaidEvent(bob, 1, true)),
        };
        var (when, forAlice, forBob) = row;
        var ability = new TriggeredAbility(source, alice, when, effects: []);
        when.Matches(forAlice, ability).Should().BeTrue("Alice controls the source");
        when.Matches(forBob, ability).Should().BeFalse();

        game.Services.Effects.Register(ControlEffects.Gain(source, bob));

        when.Matches(forAlice, ability).Should().BeFalse("Bob controls the source now");
        when.Matches(forBob, ability).Should().BeTrue();
    }

    [Fact]
    public void AStolenAnimationModule_SeesItsNewControllersPermanents()
    {
        using var game = new TestGame();
        var module = (Permanent)game.Place(game.Alice, "Animation Module");
        game.Services.Effects.Register(ControlEffects.Gain(module, game.Bob));
        var alices = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        using (game.Game.EnterScope()) Majik.Core.Services.CountersService.Add(alices, CounterType.PlusOnePlusOne, 1);
        game.Services.Triggers.PendingCount.Should().Be(0);
        using (game.Game.EnterScope()) Majik.Core.Services.CountersService.Add(bobs, CounterType.PlusOnePlusOne, 1);
        game.Services.Triggers.PendingCount.Should().Be(1);
    }

    // CR 108.4, 109.5: a card in a graveyard has no controller, so "you" is its owner, whoever controlled it as it died.
    [Fact]
    public void AnOvalchaseDaredevilThatDiedStolen_WatchesItsOwnersArtifacts()
    {
        using var game = new TestGame();
        var daredevil = (Permanent)game.Place(game.Alice, "Ovalchase Daredevil");
        game.Services.Effects.Register(ControlEffects.Gain(daredevil, game.Bob));
        game.Leave(daredevil, ZoneType.Graveyard);
        daredevil.Zone.Should().Be(ZoneType.Graveyard);

        game.Enter(game.Bob, "Ornithopter");
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Enter(game.Alice, "Ornithopter");
        game.Services.Triggers.PendingCount.Should().Be(1);
    }

    // The record for an artifact: "you" is read as the ability triggers too (CR 603.3a).
    [Fact]
    public void ArtifactYouControlEnters_IsTheNewControllersAbility_AfterAStealToo()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Artifact)));
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));

        game.Enter(game.Alice, "Ornithopter");
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Enter(game.Bob, "Ornithopter");
        game.Services.Triggers.PendingCount.Should().Be(1);
    }
}
