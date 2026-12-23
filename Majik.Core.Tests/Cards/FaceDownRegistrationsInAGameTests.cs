using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.Core.Tests.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Cards;

/// <summary>
/// #6082, CR 708.2a, 708.8: a permanent that is face down has no abilities of its own, so what its printed
/// abilities put into the game (continuous, replacement and prevention effects, the rule stores for casting,
/// activating, attacking, playing from a zone, drawing and flash) exists only while it is face up. Turned face
/// up it is the same object and its abilities apply again. What other objects gave it stays (CR 611.2, 613.1f).
/// Every row reads what the rule changes, through the game's own services, with the card up, down and up again.
/// </summary>
[Trait("Category", "Guard")]
public sealed class FaceDownRegistrationsInAGameTests
{
    private sealed record Row(string Card, Func<TestGame, (Permanent Card, Func<object?> Read)> Setup, object? Up, object? Down);

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Enter(player, name);

    private static Instant Bolt(Player owner) => new("Lightning Bolt", "R") { Owner = owner };

    private static bool Restricted(Player player) => CastingRestrictions.MustCastFromHand(player);

    private static int Gained(TestGame game, Player player, int amount) =>
        game.Services.Replacements.Apply(new Majik.Core.Effects.LifeGainIntent(player, amount))?.Amount ?? 0;

    private static bool Blockable(TestGame game, Permanent attacker, Permanent blocker) =>
        game.Services.Effects.ForbiddenBlock(attacker, blocker) is null;

    // The registrations, as a list of lines with the timestamps left out: a registration made again is stamped again (CR 613.7).
    private static IReadOnlyList<string> Registered(TestGame game) =>
        [.. RegistrationInventory.Of(game.Services).Select(line => System.Text.RegularExpressions.Regex.Replace(line, " @\\d+$", ""))];

    private static readonly Row[] Rows =
    [
        new("Drannith Magistrate", g => Entry(g, g.Alice, "Drannith Magistrate", () => Restricted(g.Bob)), true, false),
        new("Teferi, Time Raveler", g => Entry(g, g.Alice, "Teferi, Time Raveler", () =>
            new ActionValidator().ValidateAction(new CastSpellAction(Bolt(g.Bob), g.Bob, sorcerySpeedAvailable: false)).IsValid),
            false, true),
        new("Boon Reflection", g => Entry(g, g.Alice, "Boon Reflection", () => Gained(g, g.Alice, 1)), 2, 1),
        new("Rampaging Ferocidon", g => Entry(g, g.Alice, "Rampaging Ferocidon", () => Gained(g, g.Alice, 1)), 0, 1),
        new("Imperious Perfect", g => EntryWith(g, "Imperious Perfect", "Llanowar Elves", elves => ((Creature)elves).Power), 2, 1),
        new("Anthem of Champions", g => EntryWith(g, "Anthem of Champions", "Grizzly Bears", bears => ((Creature)bears).Power), 3, 2),
        new("Crucible of Worlds", g => Entry(g, g.Alice, "Crucible of Worlds",
            () => ZonePlayPermissions.Holding(g.Alice, ZoneType.Graveyard).Count), 1, 0),
        new("Ghostly Prison", g => Entry(g, g.Bob, "Ghostly Prison", () => AttackTax(g)), 2, 0),
        new("Leyline of Sanctity", g => Entry(g, g.Alice, "Leyline of Sanctity", () => g.Alice.HasHexproof), true, false),
        new("Rest in Peace", g => Entry(g, g.Alice, "Rest in Peace", () =>
        {
            var bears = Put(g, g.Alice, "Grizzly Bears");
            g.Services.Zones.MoveCard(bears, ZoneType.Battlefield, ZoneType.Graveyard);
            return bears.Zone;
        }), ZoneType.Exile, ZoneType.Graveyard),
        new("Bender's Waterskin", g =>
        {
            var skin = Put(g, g.Alice, "Bender's Waterskin");
            return (skin, () =>
            {
                if (!skin.IsTapped) skin.Tap();
                return ExtraUntap(g);
            });
        }, true, false),
        new("Necrodominance", g => Entry(g, g.Alice, "Necrodominance", () => SkipDrawRegistry.ShouldSkipDraw(g.Alice)), true, false),
        new("Vivien, Champion of the Wilds", g => Entry(g, g.Alice, "Vivien, Champion of the Wilds", () =>
            FlashGrantRegistry.HasGrantedFlash(g.Game.CreateCard(g.Alice, "Grizzly Bears"))), true, false),
        new("Juggernaut", g => EntryAttacker(g, "Juggernaut", "Wall of Omens"), false, true),
        new("Signal Pest", g => EntryAttacker(g, "Signal Pest", "Grizzly Bears"), false, true),
        new("Steel Leaf Champion", g => EntryAttacker(g, "Steel Leaf Champion", "Grizzly Bears"), false, true),
        new("Urborg, Tomb of Yawgmoth", g => EntryWith(g, "Urborg, Tomb of Yawgmoth", "Plains",
            plains => g.Services.Effects.Compute(plains).Subtypes.Contains(CardSubtype.Swamp)), true, false),
    ];

    public static TheoryData<string> Names => new(Rows.Select(r => r.Card));

    private static (Permanent, Func<object?>) Entry(TestGame game, Player owner, string name, Func<object?> read) =>
        (Put(game, owner, name), read);

    private static (Permanent, Func<object?>) EntryWith(TestGame game, string name, string subject, Func<Permanent, object?> read)
    {
        var card = Put(game, game.Alice, name);
        var other = Put(game, game.Alice, subject);
        return (card, () => read(other));
    }

    private static (Permanent, Func<object?>) EntryAttacker(TestGame game, string name, string blocker)
    {
        var card = Put(game, game.Alice, name);
        var blocking = Put(game, game.Bob, blocker);
        return (card, () => Blockable(game, card, blocking));
    }

    private static object? AttackTax(TestGame game)
    {
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var request = new AttackRequest(game.Alice, [attacker], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        return request.CostOf(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]))?.TotalValue ?? 0;
    }

    private static object? ExtraUntap(TestGame game) =>
        UntapStepRestrictions.ExtraUntapsDuring(game.Bob).Any(p => p.Name == "Bender's Waterskin");

    // CR 708.2a, 708.8: up, down, up again — it applies, it ends, it applies once.
    [Theory]
    [MemberData(nameof(Names))]
    public void APrintedRegistration_EndsWhileFaceDown_AndReturnsWhenTurnedUp(string name)
    {
        var row = Rows.Single(r => r.Card == name);
        using var game = new TestGame(carol: new());
        var (card, read) = row.Setup(game);
        var registered = Registered(game);

        read().Should().Be(row.Up, "face up, the printed ability applies");

        card.MarkFaceDown();
        read().Should().Be(row.Down, "a face-down permanent has no abilities (CR 708.2a)");

        card.TurnFaceUp();
        read().Should().Be(row.Up, "turned face up it is the same object with its abilities (CR 708.8)");
        Registered(game).Should().Equal(registered, "turning it up again registers each once");
    }

    // CR 400.7, 708.9: a face-down permanent that returns from a hand is a new object, face up, and registers once.
    [Theory]
    [MemberData(nameof(Names))]
    public void AFaceDownPermanentThatReturnsFromTheHand_RegistersAfreshOnce(string name)
    {
        var row = Rows.Single(r => r.Card == name);
        using var game = new TestGame(carol: new());
        var (card, read) = row.Setup(game);
        card.MarkFaceDown();
        card.TurnFaceUp();
        read().Should().Be(row.Up);
        card.MarkFaceDown();
        game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Hand);
        game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield);
        card.IsFaceDown.Should().BeFalse("a card that returns is a new object (CR 400.7)");
        read().Should().Be(row.Up, "and it registers afresh, once");
    }

    // CR 708.2a: what a permanent grants itself while a condition holds is an ability too. A card manifested with one
    // announces no effect (every seat and spectator receives those events) until it is turned face up.
    [Theory]
    [InlineData("Ghitu Lavarunner")]
    [InlineData("Goblin Tomb Raider")]
    [InlineData("Serra Ascendant")]
    [InlineData("Spineseeker Centipede")]
    [InlineData("Wildfire Wickerfolk")]
    public void AManifestedCardWithAConditionalSelfGrant_AnnouncesNoEffect_UntilItIsTurnedUp(string name)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, name, ZoneType.Library);
        var added = game.Record<Majik.Core.Events.ContinuousEffectAddedEvent>();
        var removed = game.Record<Majik.Core.Events.ContinuousEffectRemovedEvent>();

        var manifested = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;
        added.Should().BeEmpty("it has no abilities face down");

        using (game.Game.EnterScope()) manifested.TurnFaceUp();
        added.Should().NotBeEmpty("it has its abilities face up").And.OnlyContain(e => ReferenceEquals(e.Effect.Source, manifested));
        var (granted, registered) = (added.Count, Registered(game));

        using (game.Game.EnterScope()) manifested.MarkFaceDown();
        removed.Should().HaveCount(granted);
        using (game.Game.EnterScope()) manifested.TurnFaceUp();
        Registered(game).Should().Equal(registered, "turning it up again registers each once");

        using (game.Game.EnterScope()) manifested.MarkFaceDown();
        var before = removed.Count;
        game.Services.Zones.MoveCard(manifested, ZoneType.Battlefield, ZoneType.Graveyard);
        removed.Should().HaveCount(before, "it granted nothing as it left");
    }

    [Fact]
    public void BoonReflection_TurnedFaceDownBetweenTwoGains_DoublesOnlyTheFirst()
    {
        using var game = new TestGame();
        var boon = Put(game, game.Alice, "Boon Reflection");

        Gained(game, game.Alice, 1).Should().Be(2);
        boon.MarkFaceDown();
        Gained(game, game.Alice, 1).Should().Be(1);
    }

    // CR 611.3a: another source of the same restriction keeps it.
    [Fact]
    public void TwoMagistrates_OneTurnedDown_TheOtherStillRestricts()
    {
        using var game = new TestGame();
        var first = Put(game, game.Alice, "Drannith Magistrate");
        var second = Put(game, game.Alice, "Drannith Magistrate");

        first.MarkFaceDown();
        Restricted(game.Bob).Should().BeTrue();
        second.MarkFaceDown();
        Restricted(game.Bob).Should().BeFalse();
        first.TurnFaceUp();
        Restricted(game.Bob).Should().BeTrue();
    }

    // CR 110.2, 708.8: control changed while it was face down; turned up it restricts its new controller's opponents.
    [Fact]
    public void AStolenFaceDownMagistrate_TurnedUp_RestrictsItsNewControllersOpponents()
    {
        using var game = new TestGame(carol: new());
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");

        magistrate.MarkFaceDown();
        magistrate.ChangeController(game.Bob);
        Restricted(game.Alice).Should().BeFalse();
        Restricted(game.Carol).Should().BeFalse();

        magistrate.TurnFaceUp();
        Restricted(game.Alice).Should().BeTrue();
        Restricted(game.Carol).Should().BeTrue();
        Restricted(game.Bob).Should().BeFalse("its controller is not an opponent of itself");
    }

    // CR 800.4a: the owner leaves while Bob controls it face down; nothing of it is left anywhere.
    [Fact]
    public async Task AnOwnerWhoConcedes_LeavesNothingOfAFaceDownPermanentInAnyStore()
    {
        using var game = new TestGame(carol: new());
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        magistrate.MarkFaceDown();
        magistrate.ChangeController(game.Bob);
        var id = magistrate.InstanceId;

        var conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await conceded;

        game.Alice.HasLost.Should().BeTrue();
        RegistrationInventory.Of(game.Services).Should().NotContain(line => line.Contains($"card:{id}"));
        Restricted(game.Carol).Should().BeFalse();
        magistrate.ActiveBattlefieldRegistrations.Should().Be(0);
    }

    // CR 613: a copy of the game has what the game has: nothing from the face-down card, and turning it up in
    // the copy only changes the copy. A copy of a copy does the same.
    [Fact]
    public void ACopyOfAGame_HasNoRestrictionFromAFaceDownMagistrate_AndTurningItUpThereDoesNotReachTheGame()
    {
        using var game = new TestGame(carol: new());
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        magistrate.MarkFaceDown();

        using var copy = new GameCopy(game);
        Restricted(copy.Of(game.Bob)).Should().BeFalse("the copy has no restriction from a face-down permanent");

        using (var nested = copy.Fork())
        {
            Restricted(nested.Of(copy.Of(game.Bob))).Should().BeFalse();
            nested.Of(copy.Of(magistrate)).TurnFaceUp();
            Restricted(nested.Of(copy.Of(game.Bob))).Should().BeTrue("turned up in the nested copy: one restriction there");
        }

        Restricted(copy.Of(game.Bob)).Should().BeFalse("the nested copy did not reach its source");
        copy.Of(magistrate).TurnFaceUp();
        Restricted(copy.Of(game.Bob)).Should().BeTrue("turned up in the copy: one restriction there");
        using (game.Game.EnterScope()) Restricted(game.Bob).Should().BeFalse("none in the game it copies");
        magistrate.IsFaceDown.Should().BeTrue();
    }

    [Fact]
    public void ACopyOfAGame_CarriesAFaceUpMagistrateOnceAndFaceDownEndsItThere()
    {
        using var game = new TestGame(carol: new());
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");

        using var copy = new GameCopy(game);
        Restricted(copy.Of(game.Bob)).Should().BeTrue();
        copy.Of(magistrate).MarkFaceDown();
        Restricted(copy.Of(game.Bob)).Should().BeFalse();
        using (game.Game.EnterScope()) Restricted(game.Bob).Should().BeTrue("the game it copies is unchanged");
    }

    // CR 400.7, 708.9: bounced, blinked or exiled while face down: no entry twice, none left behind.
    [Theory]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Library)]
    [InlineData(ZoneType.Graveyard)]
    public void AFaceDownPermanent_ThatLeaves_LeavesNoRegistrationAndEntersAfresh(ZoneType to)
    {
        using var game = new TestGame();
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        var before = RegistrationInventory.Of(game.Services);
        magistrate.MarkFaceDown();

        game.Services.Zones.MoveCard(magistrate, ZoneType.Battlefield, to);

        Restricted(game.Bob).Should().BeFalse();
        RegistrationInventory.Of(game.Services).Should().NotEqual(before).And.NotContain(line => line.Contains($"card:{magistrate.InstanceId}"));
        game.Services.Zones.MoveCard(magistrate, to, ZoneType.Battlefield);
        Restricted(game.Bob).Should().BeTrue("a new object, face up");
        RegistrationInventory.Of(game.Services).Should().Equal(before, "no entry twice, none left behind");
    }
    // CR 708.8, 614.12: the object is the same one, so what was chosen as it entered is still chosen.
    [Fact]
    public async Task PithingNeedle_TurnedFaceUp_StillNamesTheSameCard()
    {
        using var game = new TestGame();
        game.Script(game.Alice).QueueCardName("Mind Stone");
        var needle = (Permanent)game.Game.CreateCard(game.Alice, "Pithing Needle");
        game.PushSpell(game.Alice, needle);
        await game.ResolveAsync();
        needle.Zone.Should().Be(ZoneType.Battlefield);
        ActivatedAbilityRestrictions.IsNameRestricted("Mind Stone").Should().BeTrue();
        var id = needle.InstanceId;

        needle.MarkFaceDown();
        ActivatedAbilityRestrictions.IsNameRestricted("Mind Stone").Should().BeFalse("no abilities while face down");

        needle.TurnFaceUp();
        needle.InstanceId.Should().Be(id);
        ActivatedAbilityRestrictions.IsNameRestricted("Mind Stone").Should().BeTrue("the same choice, as the same object");
        ActivatedAbilityRestrictions.IsNameRestricted("Lightning Bolt").Should().BeFalse();
    }

    // CR 611.2a, 611.2c: what a resolved effect did goes on whatever happens to the object that made it.
    [Fact]
    public async Task AResolvedUntilEndOfTurnEffect_GoesOn_WhenItsSourceIsThenTurnedFaceDown()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var dragon = (Creature)Put(game, game.Alice, "Shivan Dragon");
        var elves = (Creature)Put(game, game.Alice, "Llanowar Elves");
        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, dragon.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        dragon.Power.Should().Be(6);

        dragon.MarkFaceDown();
        dragon.Power.Should().Be(3, "a 2/2 with the +1/+0 the resolved ability gave it");
        elves.Power.Should().Be(1);
    }

    // CR 613.1f, 611.3: the ability an Aura gives is the Aura's, so it stays on a face-down creature.
    [Fact]
    public void AnAbilityAnAuraGives_StaysOnAFaceDownCreature()
    {
        using var game = new TestGame();
        var bears = (Creature)Put(game, game.Alice, "Grizzly Bears");
        var rancor = Put(game, game.Alice, "Rancor");
        rancor.AttachTo(bears);
        bears.Power.Should().Be(4);

        bears.MarkFaceDown();
        bears.Power.Should().Be(4, "2/2 and Rancor's +2/+0");
        bears.TurnFaceUp();
        bears.Power.Should().Be(4);

        rancor.MarkFaceDown();
        bears.Power.Should().Be(2, "Rancor itself no longer has its printed static ability");
    }

    // CR 702.168a, 708.2a: what the cloak gave the face-down permanent is its own ability.
    [Fact]
    public async Task ACloakedCreature_KeepsItsWard_WhetherOrNotAnythingIsRegistered()
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears", "Mountain"]));
        game.Enter(game.Alice, "Cryptic Coat");
        await game.ResolveAsync();
        var faceDown = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsFaceDown);

        faceDown.EffectiveAbilities.OfType<KeywordAbility>().Should().Contain(a => a.Keyword == "Ward");
        faceDown.MarkFaceDown();
        faceDown.EffectiveAbilities.OfType<KeywordAbility>().Should().Contain(a => a.Keyword == "Ward");
    }

    // CR 708.10: a permanent that copies Drannith Magistrate is a blank 2/2 while face down, and a copy again when turned up.
    [Fact]
    public async Task ACopyOfAMagistrate_TurnedFaceDown_RestrictsNobody()
    {
        using var game = new TestGame();
        var magistrate = Put(game, game.Bob, "Drannith Magistrate");
        var clone = (Permanent)game.Game.CreateCard(game.Alice, "Clone");
        game.Script(game.Alice).QueueFromPile(_ => magistrate);
        game.PushSpell(game.Alice, clone);
        await game.ResolveAsync();
        Restricted(game.Alice).Should().BeTrue("Bob's Magistrate");
        Restricted(game.Bob).Should().BeTrue("Alice's Clone is a Magistrate too");
        magistrate.MarkFaceDown();
        Restricted(game.Alice).Should().BeFalse();
        Restricted(game.Bob).Should().BeTrue();

        clone.MarkFaceDown();
        Restricted(game.Bob).Should().BeFalse("a face-down copy is a vanilla 2/2 (CR 708.10)");
        clone.TurnFaceUp();
        Restricted(game.Bob).Should().BeTrue();
    }

    [Fact]
    public void FlashFollowsTheControllerWhenVivienIsTurnedUp()
    {
        using var game = new TestGame();
        var vivien = Put(game, game.Alice, "Vivien, Champion of the Wilds");
        var mine = game.Game.CreateCard(game.Alice, "Grizzly Bears");
        var theirs = game.Game.CreateCard(game.Bob, "Grizzly Bears");
        vivien.MarkFaceDown();
        vivien.ChangeController(game.Bob);
        FlashGrantRegistry.HasGrantedFlash(theirs).Should().BeFalse();
        vivien.TurnFaceUp();
        FlashGrantRegistry.HasGrantedFlash(mine).Should().BeFalse();
        FlashGrantRegistry.HasGrantedFlash(theirs).Should().BeTrue();
    }

    [Fact]
    public void EachDrawSkipUsesTheSameLifetimeIncludingTheDirectFactoryOverloads()
    {
        using var game = new TestGame();
        var wiring = YawgmothsBargainFactory.Create(game.Alice, registerSkipDraw: true);
        using var cleanup = wiring.Cleanup;
        foreach (var enchantment in new[]
            { wiring.Card, NecropotenceFactory.Create(game.Alice), SolitaryConfinementFactory.Create(game.Alice) })
        {
            SkipDrawRegistry.ShouldSkipDraw(game.Alice).Should().BeFalse();
            game.Enter(game.Alice, enchantment);
            SkipDrawRegistry.ShouldSkipDraw(game.Alice).Should().BeTrue();
            enchantment.MarkFaceDown();
            SkipDrawRegistry.ShouldSkipDraw(game.Alice).Should().BeFalse();
            enchantment.TurnFaceUp();
            SkipDrawRegistry.ShouldSkipDraw(game.Alice).Should().BeTrue();
            game.Leave(enchantment, ZoneType.Hand);
            SkipDrawRegistry.ShouldSkipDraw(game.Alice).Should().BeFalse();
        }
    }

    [Fact]
    public void ACopyOfAFaceDownMagistrate_NeverAcquiresItsRestriction()
    {
        using var game = new TestGame();
        var hidden = Put(game, game.Bob, "Drannith Magistrate");
        var copy = Put(game, game.Alice, "Grizzly Bears");
        hidden.MarkFaceDown();
        CopyEffects.RegisterCopy(game.Services.Effects, copy, hidden);
        hidden.TurnFaceUp();
        Restricted(game.Alice).Should().BeTrue();
        Restricted(game.Bob).Should().BeFalse("the copy took only the face-down values (CR 707.2)");
    }

    [Fact]
    public void AResolvedRestrictionKeepsItsTimestamp_TheStaticOneFollowsItsPermanent()
    {
        using var game = new TestGame();
        var pest = Put(game, game.Alice, "Signal Pest");
        var effects = game.Services.Effects;
        var resolved = RuleEffects.Cant(CombatRestriction.CannotBlock, pest);
        effects.Register(resolved);
        var original = resolved.Timestamp;
        var printed = effects.RegisteredEffects.Single(e => ReferenceEquals(e.StaticAbilityOf, pest));
        printed.Timestamp.CompareTo(original).Should().BeNegative();
        pest.MarkFaceDown();
        var down = pest.Timestamp;
        down.CompareTo(original).Should().BePositive();
        effects.HasRestriction(pest, CombatRestriction.CannotBlock).Should().BeTrue();
        pest.TurnFaceUp();
        pest.Timestamp.CompareTo(down).Should().BePositive();
        printed.Timestamp.Should().Be(pest.Timestamp);
        resolved.Timestamp.Should().Be(original);
        effects.ExpireEndOfTurn();
        effects.HasRestriction(pest, CombatRestriction.CannotBlock).Should().BeFalse();
    }

    [Fact]
    public void AModalLandRegistersOnlyItsChosenFace()
    {
        using var game = new TestGame();
        var land = SoporificSpringsFactory.Create(game.Alice);
        int front = 0, back = 0;
        land.AddBattlefieldRegistration(() => { front++; return () => front--; }, faceOrdinal: 0);
        land.AddBattlefieldRegistration(() => { back++; return () => back--; }, faceOrdinal: 1);
        game.Place(game.Alice, land);
        (front, back).Should().Be((0, 1));
        game.Leave(land, ZoneType.Hand);
        (front, back).Should().Be((0, 0));
    }

    // The resolved return effect makes the Troll an Aura in layer 4 and gives
    // it the granting ability in layer 6, after face-down values in layer 1b.
    // An ordinary Aura's printed grant does not survive (CR 611.2e, 613.1f).
    [Fact]
    public async Task TheGrantOfAnAuraAnEffectMade_StaysWhileItIsFaceDown()
    {
        using var game = new TestGame();
        var forest = (Permanent)game.Enter(game.Alice, "Forest");
        var troll = (Permanent)game.Enter(game.Alice, "Old-Growth Troll");
        game.Script(game.Alice).QueueFromPile(_ => forest);
        game.Services.Zones.MoveCard(troll, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();
        var aura = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Single(c => c.HasType(CardType.Enchantment) && c.HasSubtype(CardSubtype.Aura));
        aura.AttachedTo.Should().BeSameAs(forest);
        var granted = forest.Abilities.OfType<ActivatedAbility>().Count();
        granted.Should().BeGreaterThan(0, "the Aura gives the Forest its sacrifice ability");

        aura.MarkFaceDown();
        game.Services.Effects.SyncAbilityGrants();
        game.Services.Effects.RegisteredEffects.Count(e => e.StaticAbilityOf == aura && e.IsLive()).Should().Be(2);
        forest.Abilities.OfType<ActivatedAbility>().Count().Should().Be(granted, "the effect gave the Aura these abilities (CR 611.2)");
        aura.TurnFaceUp();
        forest.Abilities.OfType<ActivatedAbility>().Count().Should().Be(granted);
    }
}
