using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;
using Majik.Core.Keywords;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cells of <see cref="TargetedDamageFamily"/> (#6121, #6487), each a real game. The baseline plays every reading the pool prints
/// in an instant built from the family's own spell (<see cref="TargetedDamageProof"/>). Control change, three seats, copy and a
/// target that leaves and returns sweep the named games (<see cref="TargetedDamageSpellGame"/>). The replacement cells and
/// the source cells are cast by name. Each additional spell paragraph or face needs its own proof (CR 608.2c).
/// </summary>
/// <remarks>
/// What is not driven because no spell can reach it (#6159): a spell's own keywords (deathtouch, lifelink, infect, wither) as
/// the source of this damage. What the funnel does with a recipient of every kind is <c>DealDamageRecipientsInAGameTests</c>
/// (#6167), and the spell-level controls are <c>DealDamageResolutionTests</c> (#6160).
/// </remarks>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TargetedDamageProofTests(ITestOutputHelper output)
{
    private const string F = "line.targeted-damage";
    private const string Frame = TargetedDamageFamily.SpellFrame;
    private const string Combat = TargetedDamageFamily.CombatSpellPartition;
    private const string Player = TargetedDamageFamily.PlayerSpellPartition;
    private const string X = TargetedDamageFamily.AnnouncedXPartition;

    internal static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TargetedDamageFamily.FamilyName);

    private static TargetedDamageProof Proof() => new();

    private static Card InHand(TestGame game, Player owner, string name)
    {
        var card = game.Place(owner, name, ZoneType.Hand);
        game.AddMana(owner, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        return card;
    }

    // ── The readings ────────────────────────────────────────────────────

    [Theory]
    [InlineData(false, 50)]
    [InlineData(true, 15)]
    public void EveryPoolReading_RendersBackAsTheLineItWasReadFrom_AndDefinesTheTargetedSpell(bool combat, int count)
    {
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.Number, l.RecordText, Reading: Family.Read(c.Card, l.RecordText))))
            .Where(x => x.Reading is not null && !RecipientDamageSpellGame.Handles(x.Reading)
                && TargetedDamageProof.IsCombat(x.Reading) == combat).ToList();

        output.WriteLine($"{lines.Count} printed paragraphs on {lines.Select(l => l.Card.Name).Distinct().Count()} cards");
        lines.Should().HaveCount(count);
        lines.Select(l => l.Card.Name).Distinct().Should().HaveCount(count);
        lines.GroupBy(l => TargetedDamageProof.AmountOf(l.Reading!)).OrderBy(g => g.Key).Select(g => (g.Key, g.Count()))
            .Should().Equal(combat ? [(2, 2), (3, 3), (4, 6), (5, 4)]
                : [(1, 2), (2, 3), (3, 6), (4, 17), (5, 16), (6, 3), (7, 2), (13, 1)]);
        var target = combat ? TargetedDamageFamily.AttackingOrBlockingCreature : TargetSpec.CreaturePermanent;
        foreach (var (card, _, text, reading) in lines)
        {
            Family.TryRender(reading!).Should().Be(text, card.Name);
            Family.Read(card, Family.TryRender(reading!)!).Should().Be(reading, card.Name);
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading, card.Name);
            var amount = TargetedDamageProof.AmountOf(reading!);
            Family.DefineSpell(reading!).Should().Be(
                new SpellDef(Seq.Of(target), new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount))),
                card.Name);
            Family.Define(reading!).Should().BeNull("the line is the spell, never an ability of the card");
        }
        Proof().PoolReadings.Where(r => !RecipientDamageSpellGame.Handles(r) && TargetedDamageProof.IsCombat(r) == combat).Should()
            .BeEquivalentTo(lines.Select(l => l.Reading), "every distinct reading is a case of the proof");
    }

    [Fact]
    public void EveryOtherRecipientAndXReading_RendersBackAsItsLine()
    {
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.RecordText, Reading: Family.Read(c.Card, l.RecordText))))
            .Where(x => x.Reading is not null && RecipientDamageSpellGame.Handles(x.Reading)).ToList();

        lines.Should().NotBeEmpty();
        foreach (var (card, text, reading) in lines)
        {
            Family.TryRender(reading!).Should().Be(text, card.Name);
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading, card.Name);
            var spell = Family.DefineSpell(reading!)!;
            spell.Targets.Should().ContainSingle().Which.Description.Should()
                .Be(RecipientDamageSpellGame.ShapeOf(RecipientDamageSpellGame.KindOf(reading!)).Phrase, card.Name);
        }
        Proof().PoolReadings.Where(RecipientDamageSpellGame.Handles).Should().BeEquivalentTo(lines.Select(l => l.Reading));
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void EachSpellPartitionHasItsOwnCards()
    {
        if (!FamilyCards.ReleaseUses(Family)) return;
        using var allCards = CardFilter.EveryCard();
        Family.Info.Partitions.Should().Equal(Frame, Combat, Player, X);
        Family.Info.Form.Should().Be(ProofForm.Scenarios);
        Proof().CardsIn(Frame).Should().BeEquivalentTo(TargetedDamageLinesInAGameTests.WithoutCycling().Select(row => (string)row[0])
            .Concat(TargetedDamageLinesInAGameTests.WithTypecycling().Select(row => (string)row[0]))
            .Concat(TargetedDamageLinesInAGameTests.WithSelfCycleTrigger().Select(row => (string)row[0]))
            .Concat(((IEnumerable<object[]>)TargetedDamageLinesInAGameTests.WithCascade()).Select(row => (string)row[0]))
            .Concat(((IEnumerable<object[]>)TargetedDamageLinesInAGameTests.WithDiscardCast()).Select(row => (string)row[0]))
            .Concat(((IEnumerable<object[]>)TargetedDamageLinesInAGameTests.WithRequiredPayment()).Select(row => (string)row[0]))
            .Concat(["Collision // Colossus", "Heated Debate", "Leaf Arrow", "Magmatic Sinkhole", "Pierce the Sky", "Rending Volley", "Roast", "Sear", "Shredding Winds", "Strafe", "Strangle", "Sunlance", "Tears of Valakut",
                "Thundering Rebuke", "Unholy Heat"])
            .Concat(SpellParagraphsInAGameTests.Composed.Where(HasSecondPrintedInstruction)));
        Proof().CardsIn(Combat).Should().BeEquivalentTo(TargetedDamageLinesInAGameTests.CombatInstants().Select(row => (string)row[0]));
        Proof().CardsIn(Player).Should().BeEquivalentTo(["Burning Fields", "Flame Jet", "Inferno Jet", "Lava Axe", "Lava Spike",
            "Sarkhan's Catharsis", "Scorching Missile", "Searing Flesh"]);
        Proof().CardsIn(X).Should().BeEquivalentTo(new[] { "Blaze", "Heat Ray", "Torch Breath", "Volcanic Geyser" }
            .Concat(SpellParagraphsInAGameTests.Composed.Where(SpellParagraphsInAGameTests.CreatesQuotedLandfallTokenAfterDamage))
            .Concat(TargetedDamageLinesInAGameTests.WithOptionalPrice()));
    }

    private static bool HasSecondPrintedInstruction(string name) => SpellParagraphsInAGameTests.DamagesThenExilesWithDelirium(name)
        || SpellParagraphsInAGameTests.DamagesThenCreatesARole(name)
        || SpellParagraphsInAGameTests.DamagesThenMayDiscard(name);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [Trait("ReleaseCohortFiltered", "check")]
    public void TheCardsAreEachPlayableOrRefusedByTheirOtherLines(int seats)
    {
        if (!FamilyCards.ReleaseUses(Family)) return;
        using var allCards = CardFilter.EveryCard();
        var repo = EmbeddedCardRepository.Shared;
        var all = FamilyCards.PoolLines().Where(c => c.Lines.Any(l => Family.Read(c.Card, l.RecordText) is not null))
            .Select(c => c.Card.Name).Order(StringComparer.Ordinal).ToList();
        var played = Family.PlayedCards();
        var refused = CardPlayability.RefusedIn(all, repo, seats).ToDictionary(r => r.Name, r => r.Reason);

        all.Should().HaveCount(111);
        played.Should().HaveCount(TargetedDamageLinesInAGameTests.WithoutCycling().Count
            + TargetedDamageLinesInAGameTests.WithTypecycling().Count + TargetedDamageLinesInAGameTests.CombatInstants().Count
            + TargetedDamageLinesInAGameTests.OtherRecipients().Count + TargetedDamageLinesInAGameTests.WithCycling().Count
            + TargetedDamageLinesInAGameTests.WithSelfCycleTrigger().Count + TargetedDamageLinesInAGameTests.WithCascade().Count
            + TargetedDamageLinesInAGameTests.WithDiscardCast().Count + TargetedDamageLinesInAGameTests.WithRequiredPayment().Count + 1
            + SpellParagraphsInAGameTests.Composed.Count(HasSecondPrintedInstruction));
        // Devil's Play is proved by a game of its own (FlashbackCardsInAGameTests); the family has no definition of it.
        string[] provedByGame = ["Devil's Play"];
        foreach (var name in all.Where(n => !played.Contains(n) && !provedByGame.Contains(n)))
        {
            refused.Should().ContainKey(name, $"{name} is not claimed, so a game refuses it");
            output.WriteLine($"{name} — {refused[name].ReplaceLineEndings(" ")}");
        }
        refused.Keys.Should().BeEquivalentTo(all.Except(played).Except(provedByGame), "a claimed card is playable, every other card of the row is refused");
        foreach (var name in played) CardRecords.All[name].Lines.Should().OnlyContain(l => l.IsProved, name);
        output.WriteLine($"{played.Count} playable, {refused.Count} refused, {all.Count} cards");
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(TargetedDamageLinesInAGameTests.WithRequiredPayment), MemberType = typeof(TargetedDamageLinesInAGameTests))]
    public async Task TheSpellPaysBeforeDamagingItsTarget(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (PrintedLines.Of(row).Any(line => AlternativeCastPriceInAGameTests.PlaysPrice(row, line)))
        {
            foreach (var seats in new[] { 2, 4 })
                await AlternativeCastPriceInAGameTests.Play(name, seats, damage: TargetedDamageSpellGame.AmountOf(name));
            return;
        }
        var clause = Assert.IsType<string>(AdditionalCostSentence.Find(row.OracleText));
        var cost = Assert.Single(CastCostRows.ReadRequired(clause));
        CastCostRows.Print(cost).Should().Be(clause);
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            game.SetTurn(game.Alice);
            var victim = (Permanent)game.Place(game.Bob, "Wall of Stone");
            var spell = InHand(game, game.Alice, name);
            var hits = game.Record<DamageDealtEvent>();

            (await game.CastAsync(game.Alice, spell, victim)).Should().BeFalse("the required payment is unavailable");
            spell.Zone.Should().Be(ZoneType.Hand);
            game.Services.Stack.GetAll().Should().BeEmpty();

            var payment = RequiredCastPaymentFixture.Supply(game, game.Alice, Seq.Of(cost));
            payment.PreferReturnsAndSacrifices();
            (await game.CastAsync(game.Alice, spell, victim)).Should().BeTrue();
            payment.Check();
            hits.Should().BeEmpty("the price is paid before the spell resolves");

            await game.ResolveAsync();
            var hit = hits.Should().ContainSingle().Which;
            hit.Amount.Should().Be(TargetedDamageSpellGame.AmountOf(name));
            hit.TargetCard.Should().BeSameAs(victim);
            hit.SourceCard.Should().BeSameAs(spell);
        }
    }

    // ── Baseline and mutations ──────────────────────────────────────────

    public static TheoryData<string, string?, string?> Readings() => ReadingsFor(Frame);

    public static TheoryData<string, string?, string?> CombatReadings() => ReadingsFor(Combat);

    public static TheoryData<string, string?, string?> PlayerReadings() => ReadingsFor(Player);

    public static TheoryData<string, string?, string?> XReadings() => ReadingsFor(X);

    [Theory]
    [MemberData(nameof(PlayerReadings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Player)]
    public Task Baseline_EveryPlayerReadingDamagesItsPlayer(string parameters, string? self, string? rest) =>
        ProofRunner.For(Proof()).Baseline(new LineReading(TargetedDamageFamily.FamilyName, parameters, self, rest));

    [Theory]
    [MemberData(nameof(XReadings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = X)]
    public Task Baseline_EveryXReadingDealsTheAnnouncedX(string parameters, string? self, string? rest) =>
        ProofRunner.For(Proof()).Baseline(new LineReading(TargetedDamageFamily.FamilyName, parameters, self, rest));

    private static TheoryData<string, string?, string?> ReadingsFor(string partition)
    {
        var data = new TheoryData<string, string?, string?>();
        var proof = Proof();
        foreach (var reading in proof.PoolReadings.Where(r => proof.PartitionOf(r) == partition))
            data.Add(reading.Parameters, reading.Self, reading.Rest);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Frame)]
    public Task Baseline_EveryReadingCastsAnInstantThatDamagesItsCreatureWhenItResolves(string parameters, string? self, string? rest) =>
        ProofRunner.For(Proof()).Baseline(new LineReading(TargetedDamageFamily.FamilyName, parameters, self, rest));

    [Theory]
    [MemberData(nameof(CombatReadings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Combat)]
    public Task Baseline_EveryCombatReadingDamagesItsCombatCreature(string parameters, string? self, string? rest) =>
        ProofRunner.For(Proof()).Baseline(new LineReading(TargetedDamageFamily.FamilyName, parameters, self, rest));

    // ── The per-card game, seated as a scenario says ────────────────────

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Frame)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Combat)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Player)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = X)]
    public Task ControlChange_EveryCard_ItsOwnersCardCastByAnotherPlayerDamagesForTheCaster() =>
        Sweep(Variant.ControlChange, TargetedDamageSpellGame.Plays);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Frame)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Combat)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Player)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = X)]
    public Task ThreeSeats_EveryCard_CastByTheThirdSeatAtAnotherSeatsCreature() =>
        Sweep(Variant.ThreeSeats, TargetedDamageSpellGame.Plays);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Frame)]
    [ProvesFamily(F, Scenario.Copy, Partition = Combat)]
    [ProvesFamily(F, Scenario.Copy, Partition = Player)]
    [ProvesFamily(F, Scenario.Copy, Partition = X)]
    public Task Copy_EveryCard_TheCopyDamagesFirst_AndTheOriginalResolvesOnlyWithItsTargetLeft() =>
        Sweep(Variant.Copy, TargetedDamageSpellGame.Plays);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Frame)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Combat)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Player)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = X)]
    public Task LastKnownInformation_EveryCard_ATargetThatReturnsIsANewObject_AndTheCardCastAgainDamagesOnce() =>
        Sweep(Variant.Plain, TargetedDamageSpellGame.TargetReturnsThenCastAgain);

    private async Task Sweep(Variant variant, Func<string, Variant, Task> play)
    {
        var proof = Proof();
        await proof.Sweep(Frame, variant, play, output);
        await proof.Sweep(Combat, variant, play, output);
        await proof.Sweep(Player, variant, play, output);
        await proof.Sweep(X, variant, play, output);
    }

    // ── Replacement ─────────────────────────────────────────────────────

    // CR 614.6, 608.2n: Rest in Peace exiles the spell instead of putting it into the graveyard as it finishes, but the
    // spell resolved: its instruction was done, and its damage was dealt.
    [Theory]
    [InlineData("Bathe in Dragonfire", "{2}{R}", 4, false)]
    [InlineData("Righteous Blow", "{W}", 2, true)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Frame)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Combat)]
    public async Task Replacement_RestInPeaceExilesTheResolvedSpell_AndItsDamageWasDealt(string name, string mana, int amount, bool combat)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        if (combat) TargetedDamageSpellGame.PutInCombat(game, wall, blocker: true, game.Alice);
        var hits = game.Record<DamageDealtEvent>();

        var spell = await ScenarioKit.Cast(game, game.Alice, name, mana, wall);
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Exile, "the replacement put it into exile instead of the graveyard (CR 614.6)");
        hits.Should().ContainSingle().Which.Amount.Should().Be(amount);
        wall.MarkedDamage.Should().Be(amount);
    }

    // CR 120.4b, 616.1: the controller of what is damaged orders prevention and doubling; the order changes the damage.
    [Theory]
    [InlineData("Repulsor Rays", 3)]
    [InlineData("Bathe in Dragonfire", 4)]
    [InlineData("Fiery Finish", 7)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Frame)]
    public async Task Replacement_TheAffectedControllerOrdersPreventionAndDoubling(string name, int amount)
    {
        var marks = new List<int>();
        foreach (var pick in new[] { 0, 1 })
        {
            using var game = new TestGame();
            game.Place(game.Alice, "Furnace of Rath");
            var myr = (Permanent)game.Place(game.Bob, "Darksteel Myr");
            game.Services.Replacements.Register(new FiniteDamageShield(myr, 2));
            game.Script(game.Bob).QueueReplacementOrder(pick);
            var card = InHand(game, game.Alice, name);

            (await game.CastAsync(game.Alice, card, myr)).Should().BeTrue();
            await game.ResolveAsync();

            game.Script(game.Bob).ReplacementOrdersAsked.Should().ContainSingle("the affected object's controller chooses (CR 616.1)");
            game.Script(game.Alice).ReplacementOrdersAsked.Should().BeEmpty();
            marks.Add(myr.MarkedDamage);
        }
        marks.Should().BeEquivalentTo([(amount - 2) * 2, amount * 2 - 2]);
    }

    // CR 615.7: a pool of prevention is used up across hits. A pool of 6 against 4 prevents all of the first hit and the
    // 2 left prevent part of the second.
    [Theory]
    [InlineData("Bathe in Dragonfire", 4, 6, 0, 2)]
    [InlineData("Breath of Fire", 2, 6, 0, 0)]
    [InlineData("Concentrated Fire", 5, 6, 0, 4)]
    [InlineData("Repulsor Rays", 3, 1, 2, 3)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Frame)]
    public async Task Replacement_APreventionPoolIsSharedByTwoHits(string name, int amount, int pool, int first, int second)
    {
        using var game = new TestGame();
        var myr = (Permanent)game.Place(game.Bob, "Darksteel Myr");
        var shield = new FiniteDamageShield(myr, pool);
        game.Services.Replacements.Register(shield);
        var hits = game.Record<DamageDealtEvent>();

        foreach (var expected in new[] { first, second })
        {
            var hitsBefore = hits.Count;
            var card = InHand(game, game.Alice, name);
            (await game.CastAsync(game.Alice, card, myr)).Should().BeTrue();
            await game.ResolveAsync();
            hits.Skip(hitsBefore).Select(hit => hit.Amount).Should().Equal(expected == 0 ? [] : [expected],
                "the pool prevents what it has left and damage is dealt at most once (CR 615.7)");
            myr.MarkedDamage.Should().Be(hits.Sum(h => h.Amount));
        }
        myr.MarkedDamage.Should().Be(first + second);
        shield.RemainingPool.Should().Be(Math.Max(0, pool - amount * 2));
    }

    // CR 120.4b, 615.7: a shield on a player takes part of the damage; Rest in Peace exiles the resolved spell.
    [Theory]
    [InlineData("Lava Axe", "{4}{R}", 5, 0)]
    [InlineData("Blaze", "{3}{R}", 3, 3)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Player)]
    [ProvesFamily(F, Scenario.Replacement, Partition = X)]
    public async Task Replacement_AShieldOnThePlayerAndRestInPeace(string name, string mana, int amount, int x)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        game.Services.Replacements.Register(new UnboundFinitePrevention(2));
        var hits = game.Record<DamageDealtEvent>();
        game.SetTurn(game.Alice);
        if (x > 0) game.Script(game.Alice).QueueX(x);

        var spell = await ScenarioKit.Cast(game, game.Alice, name, mana, game.Bob);
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Exile);
        hits.Should().ContainSingle().Which.Amount.Should().Be(amount - 2);
        game.Bob.LifeTotal.Should().Be(20 - (amount - 2));
    }

    private sealed class PreventNextSorceryHit(Permanent target) : IDamagePrevention
    {
        public bool OneShot => true;
        public object Tag => this;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
            intent.Source is ICard source && CurrentCharacteristics.HasType(source, CardType.Sorcery)
            && ReferenceEquals(intent.TargetCreature, target);
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) => null;
    }

    [Fact]
    public async Task Replacement_AOneShotForSorceryDamageSurvivesUnpreventableDamage()
    {
        using var game = new TestGame();
        var myr = (Permanent)game.Place(game.Bob, "Darksteel Myr");
        var lynx = game.Place(game.Alice, "Sunspine Lynx");
        game.Services.Replacements.Register(new PreventNextSorceryHit(myr));
        var hits = game.Record<DamageDealtEvent>();

        await CastBathe();
        hits.Should().ContainSingle("damage cannot be prevented while the Lynx is present (CR 615.12)");
        game.Leave(lynx, ZoneType.Graveyard);

        var other = InHand(game, game.Alice, "Breath of Fire");
        (await game.CastAsync(game.Alice, other, myr)).Should().BeTrue();
        await game.ResolveAsync();
        hits.Select(h => h.Amount).Should().Equal(4, 2);

        await CastBathe();
        hits.Select(h => h.Amount).Should().Equal(4, 2);
        await CastBathe();
        hits.Select(h => h.Amount).Should().Equal(4, 2, 4);
        myr.MarkedDamage.Should().Be(10);

        async Task CastBathe()
        {
            var bathe = InHand(game, game.Alice, "Bathe in Dragonfire");
            (await game.CastAsync(game.Alice, bathe, myr)).Should().BeTrue();
            await game.ResolveAsync();
        }
    }

    private sealed class Deferred : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource<int> Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext context, CancellationToken ct) => Task.FromResult(PriorityAction.Pass);
        public Task<int> ChooseReplacementOrderAsync(GameContext context, IReadOnlyList<string> orders, CancellationToken ct)
        {
            Asked.SetResult(orders.Count);
            return Answer.Task.WaitAsync(ct);
        }
    }

    // CR 616.1: the order is asked as the spell resolves. While it is held nothing is dealt and the shield is whole; the answer
    // is used once, one hit follows and the shield is spent as that order says.
    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 6)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Frame)]
    public async Task Replacement_AHeldOrderQuestion_DealsNothingUntilAnswered_ThenOneHit(int answer, int damage)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Furnace of Rath");
        var myr = (Permanent)game.Place(game.Bob, "Darksteel Myr");
        var shield = new FiniteDamageShield(myr, 2);
        game.Services.Replacements.Register(shield);
        var card = InHand(game, game.Alice, "Bathe in Dragonfire");
        (await game.CastAsync(game.Alice, card, myr)).Should().BeTrue();
        var agent = new Deferred();
        game.SetAgent(game.Bob, agent);
        var hits = game.Record<DamageDealtEvent>();

        var resolving = game.ResolveAsync();
        try
        {
            (await Task.WhenAny(resolving, agent.Asked.Task).WaitAsync(HangGuard.Bound)).Should().BeSameAs(agent.Asked.Task);
            (await agent.Asked.Task).Should().Be(2, "the shield and the doubler both apply");
            resolving.IsCompleted.Should().BeFalse();
            hits.Should().BeEmpty("no damage is dealt while the question is held");
            (myr.MarkedDamage, shield.RemainingPool).Should().Be((0, 2));
        }
        finally
        {
            agent.Answer.TrySetResult(answer);
            await resolving.WaitAsync(HangGuard.Bound);
        }

        hits.Should().ContainSingle().Which.Amount.Should().Be(damage);
        (myr.MarkedDamage, shield.RemainingPool).Should().Be((damage, 0));
    }

    // ── The source is the spell, and its controller is whoever controls the spell ───

    // CR 120.1, 109.5, 707.10: a doubler of "sources you control" doubles the damage of a spell its controller controls, and a
    // copy is controlled by the player who made it, not by the one who cast the original.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(F, Scenario.Copy, Partition = Frame)]
    public async Task Copy_TheCopyIsDealtByItsControllersSource_NotByTheCasters(bool counterOriginal)
    {
        // The doubler is "a source you control dealing damage to an opponent's permanent": Carol is an opponent of both.
        using var game = new TestGame(carol: new());
        game.Place(game.Bob, "Angrath's Marauders");
        var first = (Permanent)game.Place(game.Carol, "Darksteel Myr");
        var second = (Permanent)game.Place(game.Carol, "Darksteel Myr");
        game.SetTurn(game.Alice);
        var hits = game.Record<DamageDealtEvent>();
        var casts = game.Record<SpellCastEvent>();

        var spell = await ScenarioKit.Cast(game, game.Alice, "Bathe in Dragonfire", "{2}{R}", first);
        var original = (StackSpell)game.Services.Stack.Top!;
        var reverberate = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        game.Script(game.Bob).QueueTargets([original]);
        game.Script(game.Bob).QueueTargets([second]);
        (await game.CastAsync(game.Bob, reverberate)).Should().BeTrue("the spell is copied");
        if (counterOriginal)
        {
            // Put the copy on the stack, then counter the original underneath it.
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Bob));
            Fx.Counter(game.Services.Stack, original);
        }
        await game.ResolveAsync();

        hits.Select(h => h.Amount).Should().Equal(counterOriginal ? [8] : [8, 4], "Bob's doubler applies to his copy (CR 707.10)");
        hits.Should().OnlyContain(h => ReferenceEquals(h.SourceCard, spell));
        (first.MarkedDamage, second.MarkedDamage).Should().Be((counterOriginal ? 0 : 4, 8));
        casts.Should().HaveCount(2, "copying a spell does not cast it (CR 707.10)");
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
        DamageSourceScope.Current.Should().BeNull();
    }

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Frame)]
    public async Task ControlChange_ACardCastByAnotherPlayerIsDealtByTheCastersSource()
    {
        foreach (var doublerSeat in new[] { "caster", "owner" })
        {
            using var game = new TestGame(carol: new());
            var (caster, owner) = (game.Alice, game.Bob);
            game.Place(doublerSeat == "caster" ? caster : owner, "Angrath's Marauders");
            var myr = (Permanent)game.Place(game.Carol, "Darksteel Myr");
            var spell = game.Place(owner, "Bathe in Dragonfire", ZoneType.Exile);
            ExilePlayPermission.Grant(spell, caster, PermittedCastPrice.ItsManaCost);
            game.AddMana(caster, "{2}{R}");
            game.Script(caster).QueueTargets([myr]);
            var way = PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
            var hits = game.Record<DamageDealtEvent>();

            (await game.ActAsync(caster, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue();
            await game.ResolveAsync();

            hits.Should().ContainSingle().Which.Amount.Should().Be(doublerSeat == "caster" ? 8 : 4,
                "the damage is dealt by a spell its caster controls, whoever owns the card (CR 109.5)");
            spell.Zone.Should().Be(ZoneType.Graveyard);
            owner.Zones.Graveyard.GetCards().Should().Contain(spell);
        }
    }

    // ── Three seats: a seat leaves with the spell pending ──────────────────

    // CR 800.4a: a player who leaves takes the objects they own with them, from the stack and the battlefield. Alice aims
    // at Carol's creature while Bob, who has one too, is a bystander.
    [Theory]
    [InlineData("Alice")]
    [InlineData("Bob")]
    [InlineData("Carol")]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Frame)]
    public async Task ThreeSeats_ASeatLeavingWhileTheSpellWaits_TakesWhatItOwns(string leaver)
    {
        using var game = new TestGame(carol: new());
        var victim = (Permanent)game.Place(game.Carol, "Wall of Stone");
        var bystander = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var seat = game.Players.Single(p => p.Name == leaver);
        var spell = InHand(game, game.Alice, "Bathe in Dragonfire");
        var hits = game.Record<DamageDealtEvent>();
        (await game.CastAsync(game.Alice, spell, victim)).Should().BeTrue();

        var left = game.Game.ConcedeWhenNextChecked(seat);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        await left;

        seat.HasLost.Should().BeTrue();
        game.Services.Stack.GetAll().Should().BeEmpty();
        if (leaver == "Bob")
        {
            hits.Should().ContainSingle("a bystander leaving changes nothing about the hit").Which.Amount.Should().Be(4);
            victim.MarkedDamage.Should().Be(4);
            bystander.Zone.Should().NotBe(ZoneType.Battlefield);
            spell.Zone.Should().Be(ZoneType.Graveyard);
            return;
        }
        hits.Should().BeEmpty(leaver == "Alice"
            ? "the spell left with its owner (CR 800.4a)" : "the only target left with its owner, so the spell does not resolve (CR 608.2b)");
        bystander.MarkedDamage.Should().Be(0);
        if (leaver == "Carol") spell.Zone.Should().Be(ZoneType.Graveyard);
        else victim.MarkedDamage.Should().Be(0);
    }

    // CR 104.3a, 800.4a: the seat whose creature is being damaged concedes while the order of two replacements is being asked
    // of it, in a real game with the seat answered through the facade: the question is withdrawn, no damage is dealt to the
    // removed creature, the game goes on, and nothing hangs or falls back to a default answer.
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Frame)]
    public async Task ThreeSeats_TheAffectedSeatLeavingDuringTheHeldOrderQuestion_WithdrawsIt()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Repulsor Rays"], Battlefield: ["Mountain", "Furnace of Rath"]),
            new Seat(),
            new Seat(Battlefield: ["Gisela, Blade of Goldnight", "Wall of Stone"]));
        using var facade = t.Facade;
        var wall = (Permanent)t.Carol.Zones.Battlefield.GetCards().Single(c => c.Name == "Wall of Stone");
        t.PreferTargets.Add(wall.InstanceId);
        var departures = new List<Task>();
        var asked = 0;
        t.CancelPrompt = prompt =>
        {
            if (prompt.ModeOptions is null || departures.Count > 0) return false;
            asked++;
            departures.Add(facade.ConcedeAsync(t.Carol.Id));
            return true;
        };
        var hits = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(hits.Add);

        await t.RunAsync(t.InMain(() => t.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Repulsor Rays") is { } card
            ? LiveTable.Cast(card) : null)).WaitAsync(HangGuard.Bound);
        await Task.WhenAll(departures).WaitAsync(HangGuard.Bound);

        asked.Should().Be(1, "Gisela's halving and Furnace of Rath's doubling give a spell of 3 two results, so Carol was asked their order (CR 616.1)");
        t.Problems.Should().BeEmpty();
        t.Carol.HasLost.Should().BeTrue();
        hits.Should().BeEmpty("the damaged creature left the game with its owner before an answer was given");
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
        t.Alice.HasLost.Should().BeFalse();
    }
}
