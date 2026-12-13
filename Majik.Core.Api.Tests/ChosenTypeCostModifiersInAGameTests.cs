using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5652 (#3986 step 5) — CR 601.2f: the two cost reductions that read their source's state. Cloud Key
/// discounts the card type chosen as it entered (CR 614.12, 607.2d); Artist's Talent discounts noncreature
/// spells only while it is level 2 or more (CR 716.2a). Every price is a literal read off the cast option,
/// the mana prompt and the mana spent.
/// </summary>
public sealed class ChosenTypeCostModifiersInAGameTests(ITestOutputHelper output)
{
    private const string KeyPrompt = "Choose artifact, creature, enchantment, instant, or sorcery.";

    private static readonly string[] Printed = ["Artifact", "Creature", "Enchantment", "Instant", "Sorcery"];

    // ── Cloud Key through the facade ────────────────────────────────────

    /// <summary>The Key is cast, asks for one of its five types, and then the offer, the mana prompt and the
    /// lands paid agree: a creature costs one less, a sorcery does not.</summary>
    [Fact]
    [DeckValidation.Validates("Cloud Key", 1)]
    [DeckValidation.Validates("Cloud Key", 2)]
    public async Task CloudKey_CastAndAnswered_DiscountsOnlyTheChosenType()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Cloud Key", "Grizzly Bears", "Divination"],
                Battlefield: ["Forest", "Forest", "Forest", "Forest", "Island", "Island", "Island", "Island"]),
            new Seat());
        using var facade = t.Facade;
        var offered = new List<string>();
        var watch = new PriceWatch(t);
        t.ChoiceAnswer = prompt =>
        {
            if (prompt.Label != KeyPrompt) return null;
            offered.AddRange(prompt.ChoiceOptions!.Select(o => o.Label));
            return new ChoiceCommand(prompt.ChoiceView!.Kind, [prompt.ChoiceOptions!.Single(o => o.Label == "Creature").Id]);
        };
        t.Observe = watch.Observe;

        await t.RunAsync(t.InMain(
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Cloud Key")),
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Grizzly Bears")),
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Divination"))));

        t.Problems.Should().BeEmpty();
        offered.Should().Equal(Printed);
        watch.Offered("Grizzly Bears").Should().Be("{G}", "the Key chose creature");
        watch.Paid("Grizzly Bears").Should().Be("{G}");
        watch.Offered("Divination").Should().Be("{2}{U}", "a sorcery is not of the chosen type");
        watch.Paid("Divination").Should().Be("{2}{U}");
        t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears").Should().NotBeNull();
        t.In(t.Alice, ZoneType.Graveyard, "Divination").Should().NotBeNull();
        LandsTapped(t).Should().Be(7, "three for the Key, one for the Bears, three for Divination");
    }

    /// <summary>CR 104.3a, 800.4a — whoever leaves while the Key's controller is being asked: a departing
    /// chooser takes the entry with them, and another player's departure leaves the question open.</summary>
    [Theory]
    [InlineData("Alice")]
    [InlineData("Bob")]
    public async Task CloudKey_APlayerLeavesDuringItsChoice(string leaver)
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Cloud Key", "Grizzly Bears"], Battlefield: ["Forest", "Island", "Island", "Island", "Forest"]),
            new Seat(), new Seat());
        using var facade = t.Facade;
        var seat = leaver == "Alice" ? t.Alice : t.Bob;
        var departures = new List<Task>();
        var watch = new PriceWatch(t);
        t.Observe = watch.Observe;
        // The chooser's own question is withdrawn with them.
        t.CancelPrompt = prompt =>
        {
            if (leaver != "Alice" || departures.Count > 0 || prompt.Label != KeyPrompt) return false;
            departures.Add(facade.ConcedeAsync(seat.Id));
            return true;
        };
        // Another player leaves between the answer and the engine picking it up.
        t.ChoiceAnswer = prompt =>
        {
            if (prompt.Label != KeyPrompt) return null;
            if (leaver == "Bob")
            {
                var remote = facade.RemoteAgentOf(prompt.PlayerId);
                remote.BeforeAnswerPickupForTest = () =>
                {
                    remote.BeforeAnswerPickupForTest = null;
                    departures.Add(facade.ConcedeAsync(seat.Id));
                    return Task.CompletedTask;
                };
            }
            return new ChoiceCommand(prompt.ChoiceView!.Kind, [prompt.ChoiceOptions!.Single(o => o.Label == "Creature").Id]);
        };

        await t.RunAsync(t.InMain(
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Cloud Key")),
            () => t.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Grizzly Bears") is { } bears
                ? LiveTable.Cast(bears) : null)).WaitAsync(HangGuard.Bound);
        await Task.WhenAll(departures).WaitAsync(HangGuard.Bound);

        t.Problems.Should().BeEmpty();
        seat.HasLost.Should().BeTrue();
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
        if (leaver == "Alice")
        {
            t.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
            return;
        }
        watch.Paid("Grizzly Bears").Should().Be("{G}", "the Key entered with Alice's choice");
        t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears").Should().NotBeNull();
    }

    // ── Cloud Key: every type, re-entry, copies, seats ──────────────────

    [Theory]
    [InlineData(CardType.Artifact, "Mind Stone", "1", "2")]
    [InlineData(CardType.Creature, "Grizzly Bears", "G", "1G")]
    [InlineData(CardType.Enchantment, "Honor of the Pure", "W", "1W")]
    [InlineData(CardType.Instant, "Searing Spear", "R", "1R")]
    [InlineData(CardType.Sorcery, "Divination", "1U", "2U")]
    public async Task CloudKey_EachPrintedType_CostsOneLess_AndNoOtherTypeDoes(
        CardType chosen, string spell, string discounted, string full)
    {
        foreach (var (type, mana, castable) in new[]
        {
            (chosen, discounted, true),
            (chosen == CardType.Creature ? CardType.Sorcery : CardType.Creature, discounted, false),
            (chosen == CardType.Creature ? CardType.Sorcery : CardType.Creature, full, true),
        })
        {
            using var game = new TestGame();
            await EnterKey(game, game.Alice, type);
            var card = game.Place(game.Alice, spell, ZoneType.Hand);
            game.SetTurn(game.Alice);

            (await Casts(game, game.Alice, card, mana, spell == "Searing Spear" ? [game.Bob] : []))
                .Should().Be(castable, $"the Key names {type} and {spell} is offered {{{mana}}}");
            if (castable) game.Alice.ManaPool.Total.Should().Be(0);
            else card.Zone.Should().Be(ZoneType.Hand);
        }
    }

    /// <summary>CR 400.7, 614.12 — a Key that left and entered again is a new object and chooses again.</summary>
    [Fact]
    public async Task CloudKey_EnteringAgain_ChoosesAgain_AndOffTheBattlefieldDiscountsNothing()
    {
        using var game = new TestGame();
        var key = (Artifact)await EnterKey(game, game.Alice, CardType.Creature);
        game.SetTurn(game.Alice);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var sorcery = game.Place(game.Alice, "Divination", ZoneType.Hand);

        game.Leave(key, ZoneType.Exile);
        key.ChoicesMade?.CardType.Should().BeNull("the Key in exile is a new object");
        (await Casts(game, game.Alice, bears, "G")).Should().BeFalse("there is no Key on the battlefield");
        game.Alice.EmptyManaPool();

        game.Script(game.Alice).QueueChoice(options => [options.Single(o => o is CardType.Sorcery)]);
        await game.EnterAsync(game.Alice, key);

        key.ChoicesMade!.CardType.Should().Be(CardType.Sorcery);
        game.SetTurn(game.Alice);
        (await Casts(game, game.Alice, bears, "G")).Should().BeFalse("creature is the old object's choice");
        game.Alice.EmptyManaPool();
        (await Casts(game, game.Alice, sorcery, "1U")).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    /// <summary>CR 707.2, 614.12, 607.2d — a copy of a Key chooses for itself, and two Keys of one type stack.</summary>
    [Theory]
    [InlineData(CardType.Sorcery, "1G", "1U")]
    [InlineData(CardType.Creature, "G", "2U")]
    public async Task CloudKey_ACopyMakesItsOwnChoice(CardType copyChooses, string creature, string sorcery)
    {
        using var game = new TestGame();
        var key = await EnterKey(game, game.Alice, CardType.Creature);
        game.Script(game.Alice).QueueFromPile(key);
        game.Script(game.Alice).QueueChoice(options => [options.Single(o => o is CardType type && type == copyChooses)]);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Phyrexian Metamorph");

        game.Services.Effects.Compute(copy).Name.Should().Be("Cloud Key");
        copy.ChoicesMade!.CardType.Should().Be(copyChooses);
        ((Card)key).ChoicesMade!.CardType.Should().Be(CardType.Creature);
        game.SetTurn(game.Alice);
        var courser = game.Place(game.Alice, "Centaur Courser", ZoneType.Hand);
        var draw = game.Place(game.Alice, "Divination", ZoneType.Hand);

        (await Casts(game, game.Alice, courser, creature)).Should().BeTrue("{2}{G} less one for each creature Key");
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        (await Casts(game, game.Alice, draw, sorcery)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    /// <summary>CR 109.5, 108.3 — "you" is the Key's controller at three seats and after control changes.</summary>
    [Fact]
    public async Task CloudKey_DiscountsOnlyItsControllersSpells_AndFollowsControl()
    {
        using var game = new TestGame(carol: new());
        var key = (Permanent)await EnterKey(game, game.Alice, CardType.Creature);
        var bears = new[] { game.Alice, game.Bob, game.Carol }
            .ToDictionary(p => p, p => game.Place(p, "Grizzly Bears", ZoneType.Hand));

        foreach (var other in new[] { game.Bob, game.Carol })
        {
            game.SetTurn(other);
            (await Casts(game, other, bears[other], "G")).Should().BeFalse($"{other.Name} does not control the Key");
            other.EmptyManaPool();
        }

        game.Services.Effects.Register(ControlEffects.Gain(key, game.Bob));
        game.SetTurn(game.Alice);
        (await Casts(game, game.Alice, bears[game.Alice], "G")).Should().BeFalse("Alice owns the Key but does not control it");
        game.Alice.EmptyManaPool();
        game.SetTurn(game.Bob);
        (await Casts(game, game.Bob, bears[game.Bob], "G")).Should().BeTrue("Bob controls the Key");
        game.Bob.ManaPool.Total.Should().Be(0);
    }

    // CR 601.2f. Every offer rereads the Keys of the table, and a removed Key is gone at the next one.
    // The row with no Key (keys = 0) is a control and a regression guard: it passes on main too.
    [Theory]
    [InlineData(2, 0, 1, "{G}")]
    [InlineData(2, 100, 10, "{G}")]
    [InlineData(5, 10, 0, "{1}{G}")]
    [InlineData(5, 100, 1, "{G}")]
    public async Task CloudKey_RepeatedOffersStayEqual_AndARemovedKeyIsRepriced(int seats, int irrelevant, int keys, string before)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new(), erin: new());
        foreach (var seat in game.Players)
            for (var i = 0; i < irrelevant; i++)
                game.Place(seat, "Forest");
        var placed = new List<Card>();
        for (var i = 0; i < keys; i++) placed.Add(await EnterKey(game, game.Alice, CardType.Creature));
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.SetTurn(game.Alice);
        var context = game.Context();
        string Price() => Majik.Core.Game.Offering.CastOptions.Candidates(game.Alice, context)
            .Single().ManaCost.ToBraceString();

        Benchmark.Within(TimeSpan.MaxValue, () =>
        {
            for (var quote = 0; quote < 1_000; quote++) Price().Should().Be(before);
        }, elapsed => output.WriteLine(
            $"seats={seats} irrelevant={irrelevant} keys={keys} ms-per-1000={elapsed.TotalMilliseconds:F2}"));
        if (keys == 0) return;
        game.Leave(placed[0], ZoneType.Graveyard);
        Price().Should().Be(keys > 1 ? "{G}" : "{1}{G}");
    }

    // ── Artist's Talent ─────────────────────────────────────────────────

    /// <summary>The Talent is cast and levelled in a game: from level 2 the offer, the mana prompt and the lands
    /// paid price a noncreature spell one lower, and a creature as printed.</summary>
    [Fact]
    [DeckValidation.Validates("Artist's Talent", 3)]
    public async Task ArtistsTalent_FromLevelTwo_DiscountsNoncreatureSpells_InARealGame()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Artist's Talent", "Divination", "Grizzly Bears"],
                Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Island", "Island", "Forest", "Forest", "Island"],
                Library: ["Plains", "Plains", "Plains"]),
            new Seat());
        using var facade = t.Facade;
        var watch = new PriceWatch(t);
        t.Observe = watch.Observe;
        t.YesNoAnswer = false;

        await t.RunAsync(t.InMain(
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Artist's Talent")),
            () =>
            {
                var talent = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Artist's Talent");
                var levelTwo = talent.Abilities.OfType<ActivatedAbility>().First(a => a.IsSorcerySpeed);
                return new ActivateAbilityCommand(talent.InstanceId, levelTwo.Id);
            },
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Divination")),
            () => t.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Grizzly Bears") is { } bears
                ? LiveTable.Cast(bears) : null));

        t.Problems.Should().BeEmpty();
        var levelled = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Artist's Talent");
        levelled.ClassState!.CurrentLevel.Should().Be(2);
        levelled.Abilities.OfType<CostModifierAbility>().Should().ContainSingle(
            "the level 2 discount is the shared cost modifier, gated on the Talent's own level");
        watch.Offered("Divination").Should().Be("{1}{U}");
        watch.Paid("Divination").Should().Be("{1}{U}");
        t.In(t.Alice, ZoneType.Graveyard, "Divination").Should().NotBeNull();
    }

    /// <summary>CR 716.2a, 109.5, 400.7 — no discount at level 1, none for creatures or other players, it follows
    /// control, two stack, and a Talent that left and returned is level 1 again.</summary>
    [Fact]
    public async Task ArtistsTalent_DiscountsByItsOwnLevelAndItsControllersSpells()
    {
        using var game = new TestGame(carol: new());
        foreach (var seat in game.Players)
            for (var i = 0; i < 8; i++)
            {
                // Declines the Talent's own "discard a card?"; the library feeds each Divination.
                game.Script(seat).QueueYesNo(false);
                game.Place(seat, "Plains", ZoneType.Library);
            }
        var talent = (Permanent)game.Place(game.Alice, "Artist's Talent");
        Card Spell(Majik.Core.Players.Player player, string name) => game.Place(player, name, ZoneType.Hand);
        async Task Refused(Majik.Core.Players.Player player, Card card, string mana, string because)
        {
            game.SetTurn(player);
            (await Casts(game, player, card, mana)).Should().BeFalse(because);
            player.EmptyManaPool();
        }
        async Task Cast(Majik.Core.Players.Player player, Card card, string mana)
        {
            game.SetTurn(player);
            (await Casts(game, player, card, mana)).Should().BeTrue($"{player.Name} pays {{{mana}}}");
            player.ManaPool.Total.Should().Be(0);
            await game.ResolveAsync();
        }

        talent.Abilities.OfType<CostModifierAbility>().Should().BeEmpty("a level 1 Class has no level 2 ability");
        await Refused(game.Alice, Spell(game.Alice, "Divination"), "1U", "the Talent is level 1");
        await LevelUp(game, game.Alice, talent);
        talent.Abilities.OfType<CostModifierAbility>().Should().ContainSingle();
        await Refused(game.Alice, Spell(game.Alice, "Grizzly Bears"), "G", "a creature spell is not discounted");
        await Refused(game.Bob, Spell(game.Bob, "Divination"), "1U", "Bob does not control the Talent");
        await Refused(game.Carol, Spell(game.Carol, "Divination"), "1U", "Carol does not control the Talent");
        await Cast(game.Alice, Spell(game.Alice, "Divination"), "1U");

        var second = (Permanent)game.Place(game.Alice, "Artist's Talent");
        await LevelUp(game, game.Alice, second);
        await Cast(game.Alice, Spell(game.Alice, "Divination"), "U");

        game.Leave(second, ZoneType.Hand);
        await game.EnterAsync(game.Alice, second);
        second.ClassState!.CurrentLevel.Should().Be(1, "a new object is level 1 (CR 400.7, 716.2d)");
        await Refused(game.Alice, Spell(game.Alice, "Divination"), "U", "only the first Talent is level 2");

        game.Services.Effects.Register(ControlEffects.Gain(talent, game.Bob));
        await Refused(game.Alice, Spell(game.Alice, "Divination"), "1U", "Alice no longer controls a level 2 Talent");
        await Cast(game.Bob, Spell(game.Bob, "Divination"), "1U");

        game.Leave(talent, ZoneType.Graveyard);
        await Refused(game.Bob, Spell(game.Bob, "Divination"), "1U", "the Talent left the battlefield");
    }

    /// <summary>CR 707.2, 716.2d — the level is not copiable: a copy of a level 2 Talent is level 1.
    /// A regression guard: it passes on main too. A copy of a factory-built Class cannot level up yet
    /// (Majik-Gaming/majik#5777).</summary>
    [Fact]
    public async Task ArtistsTalent_ACopyOfALevelTwoTalent_IsLevelOne()
    {
        using var game = new TestGame();
        var talent = (Permanent)game.Place(game.Alice, "Artist's Talent");
        await LevelUp(game, game.Alice, talent);
        var copy = (Permanent)game.Place(game.Alice, "Honor of the Pure");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, talent);
        game.Services.Effects.SyncAbilityGrants();
        game.Services.Effects.Compute(copy).Name.Should().Be("Artist's Talent");
        game.Leave(talent, ZoneType.Graveyard);
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);
        game.SetTurn(game.Alice);

        (await Casts(game, game.Alice, spell, "1U")).Should().BeFalse("the copy has no level 2 ability");
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static async Task<Card> EnterKey(TestGame game, Majik.Core.Players.Player player, CardType chosen)
    {
        game.Script(player).QueueChoice(options => [options.Single(o => o is CardType type && type == chosen)]);
        return await game.EnterAsync(player, "Cloud Key");
    }

    private static async Task<bool> Casts(TestGame game, Majik.Core.Players.Player player, Card card, string mana,
        object[]? targets = null)
    {
        game.AddMana(player, mana);
        return await game.CastAsync(player, card, targets ?? []);
    }

    private static async Task LevelUp(TestGame game, Majik.Core.Players.Player player, Permanent talent)
    {
        game.SetTurn(player);
        game.AddMana(player, "2R");
        var levelTwo = talent.Abilities.OfType<ActivatedAbility>().First(a => a.IsSorcerySpeed);
        (await game.ActivateAsync(player, levelTwo)).Should().BeTrue();
        await game.ResolveAsync();
        talent.ClassState!.CurrentLevel.Should().Be(2);
    }

    private static int LandsTapped(LiveTable t) =>
        t.Alice.Zones.Battlefield.GetCards().OfType<Land>().Count(land => land.IsTapped);

    /// <summary>What Alice is offered and asked to pay for each spell she casts.</summary>
    private sealed class PriceWatch(LiveTable table)
    {
        private readonly Dictionary<string, string> _offered = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _paid = new(StringComparer.Ordinal);

        public string? Offered(string spell) => _offered.GetValueOrDefault(spell);
        public string? Paid(string spell) => _paid.GetValueOrDefault(spell);

        public void Observe(PromptDto prompt)
        {
            if (prompt.PlayerId != table.Alice.Id) return;
            foreach (var option in prompt.LegalActions?.CastOptions ?? [])
                if (table.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.InstanceId == option.CardInstanceId) is { } card
                    && option.Kind == "Normal")
                    lock (_offered) _offered[card.Name] = option.ManaCost;
            if (prompt.ManaPayment is { } payment)
                lock (_paid) _paid[payment.SourceName] = payment.TotalCost;
        }
    }
}
