using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The adversarial games of <see cref="DrawCardsFamily"/> (#5969) beside the scenario cells of
/// <see cref="DrawCardsProofTests"/>: what the reader refuses, what a short library does, the limits on drawing, a pump the
/// spell does before it draws and what happens to the target, a spell whose controller leaves the game, and a fork of the
/// game with the spell pending. The dredge, the copy, the control change and the three seats are the cells'; the replacement
/// questions, a quantity that is replaced and the win on an empty library are those of
/// <c>FixedDrawReplacementInAGameTests</c> and <c>DrawPrimitiveInAGameTests</c>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DrawCardsAdversarialTests
{
    private static readonly DrawCardsFamily Family = new();
    private static readonly string[] Library = ["Mountain", "Island", "Swamp", "Forest", "Plains", "Wastes", "Memnite", "Grizzly Bears"];

    private static CardEntity Host(string typeLine, string oracle = "") => new()
    {
        Name = "Host", TypeLine = typeLine, Layout = "normal", ManaCost = "{0}", OracleText = oracle,
    };

    // ── The reader ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("Draw a card.", "Instant", 1)]
    [InlineData("Draw a card.", "Sorcery", 1)]
    [InlineData("Draw a card.", "Tribal Instant — Arcane", 1)]
    [InlineData("Draw a card.", "Instant — Lesson", 1)]
    [InlineData("Draw two cards.", "Sorcery", 2)]
    [InlineData("Draw three cards.", "Instant", 3)]
    [InlineData("Draw four cards.", "Sorcery", 4)]
    [InlineData("Draw five cards.", "Instant", 5)]
    public void TheParagraphIsReadBesideAnyOther_OnAnInstantOrASorcery(string text, string typeLine, int cards)
    {
        foreach (var oracle in new[] { text, $"Target creature gets +1/+1 until end of turn.\n{text}", $"{text}\nCycling {{2}}",
                     $"Scry 1.\n{text}\nProliferate." })
            Family.Read(Host(typeLine, oracle), text)?.Parameters.Should().Be(cards.ToString(System.Globalization.CultureInfo.InvariantCulture), oracle);
        Family.Read(Host(typeLine, text), text).Should().NotBeNull();
    }

    [Theory]
    [InlineData("Draw no cards.")]
    [InlineData("Draw 0 cards.")]
    [InlineData("Draw 2 cards.")]
    [InlineData("Draw 02 cards.")]
    [InlineData("Draw six cards.")]
    [InlineData("Draw seven cards.")]
    [InlineData("Draw one cards.")]
    [InlineData("Draw two card.")]
    [InlineData("draw a card.")]
    [InlineData("Draw a card")]
    [InlineData("Draw a card. ")]
    [InlineData("Draw a card, then discard a card.")]
    [InlineData("Draw a card. Scry 1.")]
    [InlineData("Draw a card, then proliferate.")]
    [InlineData("You may draw a card.")]
    [InlineData("Draw a card unless you pay {1}.")]
    [InlineData("Draw a card if you control a creature.")]
    [InlineData("Draw a card for each creature you control.")]
    [InlineData("Draw X cards.")]
    [InlineData("Target player draws a card.")]
    [InlineData("Target opponent draws two cards.")]
    [InlineData("Each player draws a card.")]
    [InlineData("You draw a card.")]
    [InlineData("Choose one — • Draw a card. • Scry 2.")]
    [InlineData("When this spell is cast, draw a card.")]
    [InlineData("Put the top card of your library into your hand.")]
    [InlineData("Draw a card. If kicked, draw two cards instead.")]
    public void ALookAlikeIsNotRead(string text)
    {
        foreach (var typeLine in new[] { "Instant", "Sorcery" })
            Family.Read(Host(typeLine, text), text).Should().BeNull($"\"{text}\" on an {typeLine} is another line's");
    }

    [Theory]
    [InlineData("Creature — Human")]
    [InlineData("Enchantment")]
    [InlineData("Artifact")]
    [InlineData("Land")]
    [InlineData("Planeswalker — Jace")]
    [InlineData("Enchantment — Aura")]
    [InlineData("Instant // Sorcery")]
    [InlineData("Sorcery — Adventure // Creature — Giant")]
    [InlineData("Instant // Instant")]
    public void AParagraphOfAnythingButAnInstantOrASorceryWithOneFace_IsNotRead(string typeLine)
    {
        Family.Read(Host(typeLine, "Draw a card."), "Draw a card.").Should().BeNull(typeLine);
    }

    // ── A library with too few cards ────────────────────────────────────

    // CR 121.4, 121.6a, 704.5b: with exactly the cards, nothing is wrong; one short draws what is there; with none, nobody draws and
    // the controller loses at the next check. The others' libraries are not touched.
    [Theory]
    [InlineData("Divination", 2)]
    [InlineData("Harmonize", 3)]
    [InlineData("Tidings", 4)]
    [InlineData("Reach Through Mists", 1)]
    public async Task ALibraryOfExactlyTheCards_IsDrawnSafely_FewerLosesAtTheNextCheck(string name, int cards)
    {
        foreach (var held in new[] { cards, cards - 1, 0 }.Distinct())
        {
            using var game = new TestGame(alice: new(Deck: Library.Take(held).ToArray()), bob: new(Deck: Library), carol: new(Deck: Library));
            var drawn = game.Record<CardDrawnEvent>();
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
            (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
            await game.ResolveAsync();

            // The cards are the ones that were there, in order; a seat that has lost is gone from a game of three (CR 800.4a),
            // so what it drew is read off the events.
            drawn.Select(d => d.Card.Name).Should().Equal(Library.Take(Math.Min(held, cards)), $"{held} cards held, {cards} to draw");
            game.CheckStateBasedActions();
            game.Alice.HasLost.Should().Be(held < cards, held < cards ? "a draw was attempted with no card to draw (CR 704.5b)" : "the last card was drawn, not drawn from nothing (CR 121.4)");
            game.Bob.HasLost.Should().BeFalse();
            game.Carol.HasLost.Should().BeFalse();
            game.Bob.Zones.Library.Count.Should().Be(Library.Length);
            game.Carol.Zones.Hand.GetCards().Should().BeEmpty();
        }
    }

    // ── The limits on drawing ───────────────────────────────────────────

    [Fact]
    public async Task RiddlerAddsOneToTheInstructionBeforeTheIndividualDraws()
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library));
        game.Place(game.Alice, "Quantum Riddler");
        var top = game.Alice.Zones.Library.GetCards().Take(3).ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Divination", "2U");

        await game.ResolveAsync();

        drawn.Select(e => (e.Player, e.Card)).Should().Equal(top.Select(c => (game.Alice, c)), "the count increases once (CR 121.2a)");
        game.Alice.CardsDrawnThisTurn.Should().Be(3);
    }

    [Theory]
    [InlineData("Reach Through Mists", "U", false)]
    [InlineData("Divination", "2U", true)]
    public async Task AnEmptyLibraryWithAOneShotReplacementLosesOnlyOnTheNextAttempt(string name, string mana, bool loses)
    {
        using var game = new TestGame(alice: new(Deck: []), bob: new(Deck: Library));
        var drawn = game.Record<CardDrawnEvent>();
        var replacements = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Alice,
            (_, _) =>
            {
                replacements++;
                return null;
            }, oneShot: true));
        await ScenarioKit.Cast(game, game.Alice, name, mana);

        await game.ResolveAsync();

        replacements.Should().Be(1, "an empty library still offers the first draw for replacement (CR 121.6a)");
        drawn.Should().BeEmpty();
        game.Alice.HasLost.Should().Be(loses);
        game.Bob.HasLost.Should().BeFalse();
    }

    // CR 101.2, 121.2b, 614.17: Spirit of the Labyrinth limits each player to one draw each turn: a draw of two draws one, and
    // after a draw this turn it draws none. Without it nothing is limited.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task SpiritOfTheLabyrinth_LimitsAFreshDrawOfTwoToOne(bool spirit, int drawn)
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library));
        if (spirit) await game.EnterAsync(game.Bob, "Spirit of the Labyrinth");
        var events = game.Record<CardDrawnEvent>();
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        events.Should().HaveCount(drawn);
        game.Alice.CardsDrawnThisTurn.Should().Be(drawn);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(drawn);
    }

    [Fact]
    public async Task SpiritOfTheLabyrinth_AfterADrawThisTurn_StopsTheNextOne_WithNoLoss()
    {
        using var game = new TestGame(alice: new(Deck: Library.Take(1).ToArray()), bob: new(Deck: Library));
        await game.EnterAsync(game.Bob, "Spirit of the Labyrinth");
        var events = game.Record<CardDrawnEvent>();
        foreach (var name in new[] { "Reach Through Mists", "Divination" })
        {
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
            (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
            await game.ResolveAsync();
        }

        events.Should().ContainSingle("the first draw of the turn was the only one");
        game.Alice.CardsDrawnThisTurn.Should().Be(1);
        game.CheckStateBasedActions();
        game.Alice.HasLost.Should().BeFalse("a draw that cannot happen is not a draw from an empty library (CR 121.2b, 704.5b)");
    }

    // Narset limits each opponent of its controller, not the controller.
    [Fact]
    public async Task NarsetParterOfVeils_LimitsOnlyTheOpponentsOfItsController()
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library));
        await game.EnterAsync(game.Bob, "Narset, Parter of Veils");
        var events = game.Record<CardDrawnEvent>();
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
        events.Select(e => e.Player).Should().Equal(game.Alice);

        game.SetTurn(game.Bob);
        var own = game.Place(game.Bob, "Divination", ZoneType.Hand);
        game.AddMana(game.Bob, "2U");
        (await game.CastAsync(game.Bob, own)).Should().BeTrue();
        await game.ResolveAsync();
        events.Select(e => e.Player).Should().Equal(game.Alice, game.Bob, game.Bob);
    }

    // ── A pump the spell does before it draws ───────────────────────────

    // CR 608.2c, 613.4c: the creature has the pump when the draw is made, and the pump ends as the turn does (CR 514.2).
    [Fact]
    public async Task APump_IsInEffectWhenTheDrawIsMade_AndEndsAtCleanup()
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library));
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var powers = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => powers.Add(bears.GetEffectivePower()));
        var spell = await ScenarioKit.Cast(game, game.Alice, "Aggressive Urge", "1G", bears);

        await game.ResolveAsync();

        powers.Should().Equal(3);
        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((3, 3));
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(1);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        await game.RunTurnAsync(game.Bob, 2);
        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((2, 2), "until end of turn ends at cleanup");
    }

    // CR 608.2c, 704.5f: the draw is done as the spell resolves, so a creature the pump leaves with no toughness is put into the
    // graveyard afterwards by the state-based actions, not before the draw.
    [Fact]
    public async Task AfflictOnAOneOne_DrawsBeforeStateBasedActionsPutTheCreatureInTheGraveyard()
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library));
        var memnite = (Permanent)game.Place(game.Bob, "Memnite");
        var events = new List<GameEvent>();
        game.Services.EventBus.SubscribeAll(e =>
        {
            if (e is CardDrawnEvent || (e is CardMovedEvent moved && ReferenceEquals(moved.Card, memnite))) events.Add(e);
        });
        await ScenarioKit.Cast(game, game.Alice, "Afflict", "2B", memnite);

        await game.ResolveAsync();

        memnite.Zone.Should().Be(ZoneType.Graveyard, "-1/-1 on a 1/1 (CR 704.5f)");
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(1);
        events.OfType<CardDrawnEvent>().Should().ContainSingle();
        events.IndexOf(events.OfType<CardDrawnEvent>().Single()).Should().BeLessThan(events.FindIndex(e => e is CardMovedEvent),
            "the spell finished its instructions before the creature was checked");
    }

    // CR 109.5, 110.2, 608.2: changing control of the target in response changes nothing about whom the spell draws for.
    [Fact]
    public async Task ChangingControlOfTheTargetInResponse_LeavesTheSpellsControllerDrawing()
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var drawn = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Aggressive Urge", "1G", bears);
        game.Services.Effects.Register(ControlEffects.Gain(bears, game.Carol));

        await game.ResolveAsync();

        bears.Controller.Should().BeSameAs(game.Carol);
        bears.GetEffectivePower().Should().Be(3, "it is still the target, and still legal");
        drawn.Select(d => d.Player).Should().Equal(game.Alice);
        game.Carol.Zones.Hand.GetCards().Should().BeEmpty();
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
    }

    // CR 400.7, 608.2b: the target leaves and comes back as a new object, so the spell's one target is gone: it does not resolve,
    // draws nothing, and the new object has no pump.
    [Theory]
    [InlineData("Aggressive Urge", "1G")]
    [InlineData("Defiant Strike", "W")]
    public async Task ATargetThatLeavesAndComesBack_IsNoLongerTheSpellsTarget_SoNothingIsDrawn(string name, string mana)
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library));
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var drawn = game.Record<CardDrawnEvent>();
        var spell = await ScenarioKit.Cast(game, game.Alice, name, mana, bears);
        var first = bears.Ref;
        ScenarioKit.Leave(game, bears, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(bears, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        bears.Ref.Should().NotBe(first);

        await game.ResolveAsync();

        drawn.Should().BeEmpty("a spell whose only target is illegal does not resolve (CR 608.2b)");
        bears.GetEffectivePower().Should().Be(2);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Theory]
    [InlineData("Defiant Strike", "W", 1, true)]
    [InlineData("Divination", "2U", 2, false)]
    public async Task ACopyResolvesAfterTheOriginalIsCountered(string name, string mana, int count, bool targeted)
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));
        var originalTarget = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var newTarget = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var casts = game.Record<SpellCastEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var top = game.Bob.Zones.Library.GetCards().Take(count).ToArray();
        var card = await ScenarioKit.Cast(game, game.Alice, name, mana, targeted ? [originalTarget] : []);
        var original = game.Services.Stack.Top!;
        await ScenarioKit.Cast(game, game.Bob, ScenarioKit.SpellCopier, "RR", original);
        if (targeted) game.Script(game.Bob).QueueTargets([newTarget]);
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());

        var copy = game.Services.Stack.Top.Should().BeOfType<Spell>().Which;
        copy.IsCopy.Should().BeTrue();
        drawn.Should().BeEmpty();
        await ScenarioKit.Cast(game, game.Carol, "Counterspell", "UU", original);
        await game.ResolveAsync();

        casts.Select(e => e.Spell.Card.Name).Should().Equal([name, ScenarioKit.SpellCopier, "Counterspell"],
            "the copy was never cast (CR 707.10)");
        card.Zone.Should().Be(ZoneType.Graveyard);
        drawn.Select(e => (e.Player, e.Card)).Should().Equal(top.Select(c => (game.Bob, c)));
        game.Bob.Zones.Hand.GetCards().Should().Equal(top);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Carol.Zones.Hand.GetCards().Should().BeEmpty();
        originalTarget.GetEffectivePower().Should().Be(2);
        newTarget.GetEffectivePower().Should().Be(targeted ? 3 : 2, "the copy uses the new target (CR 707.10c)");
    }

    // CR 702.41a, 601.2f: Affinity for artifacts reduces what is paid, and the spell then draws as it always does.
    [Theory]
    [InlineData(0, "4U")]
    [InlineData(2, "2U")]
    public async Task ThoughtcastWithArtifacts_PaysLessAndStillDrawsTwo(int artifacts, string mana)
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library));
        for (var i = 0; i < artifacts; i++) game.Place(game.Alice, "Memnite");
        var drawn = game.Record<CardDrawnEvent>();
        var spell = game.Place(game.Alice, "Thoughtcast", ZoneType.Hand);
        game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0, "exactly what is owed was paid");
        await game.ResolveAsync();

        drawn.Should().HaveCount(2);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(2);
    }

    // CR 702.29a: cycling is an activated ability that draws one card, and casting is the spell that draws the printed number:
    // the card does one or the other, never both.
    [Theory]
    [InlineData("Hieroglyphic Illumination", "U", 2)]
    [InlineData("Boon of the Wish-Giver", "1", 4)]
    public async Task ACardCycledDrawsOneCard_ACardCastDrawsItsPrintedNumber(string name, string cyclingMana, int cast)
    {
        using var cycled = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library));
        var card = cycled.Place(cycled.Alice, name, ZoneType.Hand);
        var cycling = ZoneKeywords.AbilityOf(card, "Cycling");
        cycling.Should().NotBeNull();
        var drawn = cycled.Record<CardDrawnEvent>();
        cycled.AddMana(cycled.Alice, cyclingMana);
        (await cycled.ActivateAsync(cycled.Alice, cycling!)).Should().BeTrue();
        await cycled.ResolveAsync();
        drawn.Should().ContainSingle("cycling draws a card");
        card.Zone.Should().Be(ZoneType.Graveyard);

        using var played = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library));
        var spell = played.Place(played.Alice, name, ZoneType.Hand);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        played.AddMana(played.Alice, SpellLines.Mana(row.ManaCost));
        var cards = played.Record<CardDrawnEvent>();
        (await played.CastAsync(played.Alice, spell)).Should().BeTrue();
        await played.ResolveAsync();
        cards.Should().HaveCount(cast, "casting draws the printed number");
    }

    // ── The controller leaves the game ──────────────────────────────────

    // CR 800.4a: a player who leaves the game takes the spells they control with them: nobody draws for it. A seat that is not
    // the spell's controller leaving changes nothing about it.
    [Fact]
    public async Task TheControllerConcedingWithTheSpellPending_RemovesTheSpell_AndNobodyDraws()
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));
        var drawn = game.Record<CardDrawnEvent>();
        var spell = await ScenarioKit.Cast(game, game.Bob, "Quick Study", "2U");
        game.Services.Stack.GetAll().Should().ContainSingle();

        _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();

        game.Bob.HasLost.Should().BeTrue();
        drawn.Should().BeEmpty();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Carol.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.HasLost.Should().BeFalse();
        game.Carol.HasLost.Should().BeFalse();
        spell.Zone.Should().NotBe(ZoneType.Stack);
    }

    [Fact]
    public async Task AnotherSeatConcedingWithTheSpellPending_LeavesTheSpellDrawingForItsController()
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));
        var drawn = game.Record<CardDrawnEvent>();
        var top = game.Bob.Zones.Library.GetCards().Take(2).ToList();
        await ScenarioKit.Cast(game, game.Bob, "Quick Study", "2U");

        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();

        game.Carol.HasLost.Should().BeTrue();
        drawn.Select(d => d.Card).Should().Equal(top);
        game.Bob.Zones.Hand.GetCards().Should().Equal(top);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Bob.HasLost.Should().BeFalse();
    }

    // ── A fork of the game with the spell pending ───────────────────────

    // A search that resolves the spell in a fork draws what the live game will, and leaves the live game as it was.
    [Fact]
    public async Task AForkResolvingThePumpAndTheDraw_DoesNotMutateTheLiveGame_AndDrawsWhatItWill()
    {
        using var live = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));
        var bears = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(live, live.Alice, "Aggressive Urge", "1G", bears);
        var pending = Fingerprint(live);
        var liveDrawn = live.Record<CardDrawnEvent>();
        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true }, live.Services.Stack,
            live.Services.TurnState, EmbeddedCardRepository.Shared);
        var forkDrawn = new List<CardDrawnEvent>();
        fork.Bus.Subscribe<CardDrawnEvent>(forkDrawn.Add);

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        forkDrawn.Should().ContainSingle();
        fork.State.PlayerFor(live.Alice).Zones.Hand.GetCards().Should().ContainSingle();
        Fingerprint(live).Should().Be(pending, "the live game is where it was");
        liveDrawn.Should().BeEmpty();
        live.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        bears.GetEffectivePower().Should().Be(2);

        await live.ResolveAsync();

        liveDrawn.Select(e => (e.Player.Name, e.Card.Name)).Should().Equal(forkDrawn.Select(e => (e.Player.Name, e.Card.Name)));
        Fingerprint(fork.Game).Should().Be(Fingerprint(live));
    }

    private static string Fingerprint(TestGame game) => Fingerprint(game.Game);

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
}
