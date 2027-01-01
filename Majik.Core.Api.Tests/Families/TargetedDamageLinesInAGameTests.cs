using System.Collections.Immutable;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Abilities;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Spells;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Fixed creature-damage spells, including named definitions with a separate ability.
/// Each is cast by name for its printed cost at two and three seats (CR 115.1a, 120.1, 120.3e).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(TargetedDamageFamily), "family:targeted-damage", "row:d45bd08ad973")]
[CatalogOwner(6487, "row:9e725d73caf3")]
[PlaysFamily(TargetedDamageFamily.FamilyName)]
public sealed class TargetedDamageLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = ImmutableDictionary<string, string>.Empty;

    private static WholeLineFamily Family => FamilyRegistry.LineFamily(TargetedDamageFamily.FamilyName);

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        SpellParagraphsInAGameTests.DamagesThenExilesWithDelirium(name)
        || SpellParagraphsInAGameTests.DamagesThenCreatesARole(name)
        || SpellParagraphsInAGameTests.DamagesThenMayDiscard(name)
            ? new SpellParagraphsInAGameTests().EveryPrintedLineHasItsEffect_InPrintedOrder(name, Table.MinimumSeats)
            : TargetedDamageSpellGame.Plays(name, Variant.Plain));

    public static bool Plays(CardEntity card, PrintedLine line) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name) is { HasSplitSpellFaces: true }
        || card.Layout == "normal" && card.Faces.Count == 0
        && (PrintedLines.Of(card).All(other => other.Number == 0 || other.Number == line.Number)
            || SiblingCycling(card, line) is not null
            || SelfCyclesEventGame.HasTypedFrame(card)
            || SpellParagraphsInAGameTests.CreatesQuotedLandfallTokenAfterDamage(card.Name)
            || SpellParagraphsInAGameTests.DamagesThenExilesWithDelirium(card.Name)
            || SpellParagraphsInAGameTests.DamagesThenCreatesARole(card.Name)
            || SpellParagraphsInAGameTests.DamagesThenMayDiscard(card.Name)
            || TargetPriceReleaseGames.Covers(card.Name)
            || SiblingOfDefinedCard(card, line) is { } sibling && (GraveyardReturn.Read(card, sibling.RecordText) is not null
                || Flashback.Read(card, sibling.RecordText) is not null
                || DiscardCastLineGames.IsIndependentPrice(card, sibling)
                || OptionalCastPriceInAGameTests.PlaysPrice(card, sibling)
                || AlternativeCastPriceInAGameTests.PlaysPrice(card, sibling)
                || PaysRandomDiscard(card, sibling)
                || Suspend.Read(card, sibling) is not null && SuspendDefinitionsInAGameTests.Selects(card)
                || UncounterableSibling.Is(card, sibling)
                || StormKeywordProofTests.ReadsStorm(card, sibling)
                || CascadeKeywordProofTests.ReadsCascade(card, sibling)
                || InstructionSpellInAGameTests.ReplacesFirstParagraph(card, sibling)
                // The spell's own cost: with nothing counted on the board these games pay the printed cost (CR 601.2f).
                || OwnCost.Read(card, sibling.RecordText) is not null
                || OwnSpellCostInAGameTests.PlaysCost(card, sibling)
                || FamilyRegistry.Reader<ConvokeKeywordFamily>().Read(card, sibling) is not null
                || FamilyRegistry.Reader<PrintedSacrificeCostFamily>().Read(card, sibling) is not null));

    private static bool PaysRandomDiscard(CardEntity card, PrintedLine sibling) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0] is { } face
        && CastWayDef.RequiredOf(face) is { } cost
        && cost.Costs.Any(part => part is CostDef.RandomDiscard)
        && sibling.Text.StartsWith("As an additional cost", StringComparison.Ordinal);

    private static readonly ZoneKeywordFamily ZoneFamily = new();
    private static readonly PaidGraveyardReturnTriggerFamily GraveyardReturn = new();
    private static readonly SelfCostReductionFamily OwnCost = new();
    private static readonly FlashbackKeywordFamily Flashback = new();
    private static readonly SuspendKeywordFamily Suspend = new();

    private static CyclingDef? SiblingCycling(CardEntity card, PrintedLine spellLine) =>
        SiblingOfDefinedCard(card, spellLine) is { } other
            && (CyclingOf(ZoneFamily, card, other) ?? CyclingOf(PlainCyclingFamily, card, other)) is { } cycling ? cycling : null;

    private static CyclingDef? CyclingOf(WholeLineFamily family, CardEntity card, PrintedLine line) =>
        family.Read(card, line.RecordText) is { } read && family.Define(read) is [CyclingDef cycling] ? cycling : null;

    private static readonly CyclingFamily PlainCyclingFamily = new();

    private static PrintedLine? SiblingOfDefinedCard(CardEntity card, PrintedLine spellLine) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Where(other => other.Number != 0 && other.Number != spellLine.Number).Take(2).ToArray() is [var sibling]
            ? sibling : null;

    public static TheoryData<string, int, string, bool, string> WithTypecycling()
    {
        var data = new TheoryData<string, int, string, bool, string>();
        foreach (var (card, lines) in FamilyCards.PoolLines())
        {
            if (card.Layout != "normal" || card.Faces.Count != 0 || lines.Count != 2
                || NamedCardFactory.DeclaredDefinitionOf(card.Name) is null) continue;
            foreach (var line in lines)
            {
                if (Family.Read(card, line.RecordText) is not { } reading
                    || Family.DefineSpell(reading)?.Effect is not EffectDef.DealDamage { Amount: QuantityDef.Fixed damage }
                    || SiblingCycling(card, line) is not { Quality.Count: > 0, Price: CostDef.Mana price }) continue;
                data.Add(card.Name, damage.Value, card.ManaCost!, LineText.IsA(card, "Instant"), price.Cost);
            }
        }
        return data;
    }

    public static TheoryData<string, int, string, bool> WithoutCycling() => new()
    {
        { "Bathe in Dragonfire", 4, "{2}{R}", false },
        { "Bombard", 4, "{2}{R}", true },
        { "Breath of Fire", 2, "{1}{R}", true },
        { "Command the Storm", 5, "{4}{R}", true },
        { "Concentrated Fire", 5, "{3}{R}", true },
        { "Direct Hit", 5, "{2}{R}", false },
        { "Electrify", 4, "{3}{R}", true },
        { "Engulfing Eruption", 5, "{2}{R}{R}", false },
        { "Explosive Shot", 4, "{1}{R}", false },
        { "Fiery Finish", 7, "{4}{R}{R}", false },
        { "Fiery Impulse", 2, "{R}", true },
        { "Flame Slash", 4, "{R}", false },
        { "Inspired Fire", 4, "{3}{R}", true },
        { "Magnificent End", 5, "{4}{W}", true },
        { "Ragefire", 3, "{1}{R}", false },
        { "Repulsor Rays", 3, "{R}", false },
        { "Scattershot", 1, "{2}{R}", true },
        { "Scorching Shot", 5, "{R}{R}", false },
        { "Shivan Meteor", 13, "{3}{R}{R}", false },
        { "Spit Flame", 4, "{2}{R}", true },
        { "Squash", 6, "{4}{R}", true },
        { "Thermal Blast", 3, "{4}{R}", true },
        { "Witchstalker Frenzy", 5, "{3}{R}", true },
        { "Wrath of the Bloodmane", 4, "{2}{R}", true },
    };

    /// <summary>Every other recipient, and an announced X.</summary>
    public static TheoryData<string> OtherRecipients() => new(new[]
    {
        "Blaze", "Burning Fields", "Heat Ray", "Heated Debate", "Lava Axe", "Lava Spike", "Leaf Arrow", "Magmatic Sinkhole", "Pierce the Sky", "Rending Volley", "Roast",
        "Sarkhan's Catharsis", "Scorching Missile", "Sear",
        "Searing Flesh", "Shredding Winds", "Strafe", "Strangle", "Sunlance", "Tears of Valakut", "Thundering Rebuke",
        "Torch Breath", "Unholy Heat", "Volcanic Geyser",
    }.Concat(SpellParagraphsInAGameTests.Composed.Where(SpellParagraphsInAGameTests.CreatesQuotedLandfallTokenAfterDamage))
        .Concat(WithOptionalPrice()));

    internal static IEnumerable<string> WithOptionalPrice() => FamilyCards.PoolLines()
        .Where(row => row.Lines.Any(line => Family.Read(row.Card, line) is { } reading
            && RecipientDamageSpellGame.IsX(reading)
            && SiblingOfDefinedCard(row.Card, line) is { } sibling && OptionalCastPriceInAGameTests.PlaysPrice(row.Card, sibling)))
        .Select(row => row.Card.Name);

    /// <summary>A damage spell with plain cycling beside it (CR 702.29a).</summary>
    public static TheoryData<string> WithCycling() => ["Flame Jet", "Inferno Jet"];

    public static TheoryData<string> SplitSpells() => [OrdinarySplitSpellsInAGameTests.Collision];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(SplitSpells))]
    public async Task TheSplitHalfDamagesOnlyItsPrintedRecipient(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var table = TestGame.AtLeastSeats(seats);
            await RecipientDamageSpellGame.Plays(name, Variant.Plain);
        }
    }

    [Theory]
    [MemberData(nameof(OtherRecipients))]
    [MemberData(nameof(WithCycling))]
    public async Task TheSpellDamagesWhatItsWordsName(string name)
    {
        await RecipientDamageSpellGame.Plays(name, Variant.Plain);
        await RecipientDamageSpellGame.Plays(name, Variant.ThreeSeats);
    }

    [Theory]
    [MemberData(nameof(WithCycling))]
    public async Task TheCardCyclesForACard(string name)
    {
        using var game = new TestGame(alice: new(Deck: [name, "Forest"]), carol: new());
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == name);
        game.Place(game.Alice, card, ZoneType.Hand);
        var cycling = card.Abilities.OfType<ActivatedAbility>().Single(a => a.Definition is CyclingDef);
        game.AddMana(game.Alice, SpellLines.Mana(((CostDef.Mana)((CyclingDef)cycling.Definition!).Price).Cost));
        var hits = game.Record<DamageDealtEvent>();

        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Forest");
        card.Zone.Should().Be(ZoneType.Graveyard);
        hits.Should().BeEmpty();
    }

    public static TheoryData<string> WithRequiredPayment()
    {
        var data = new TheoryData<string>();
        var costs = FamilyRegistry.Reader<PrintedSacrificeCostFamily>();
        foreach (var (card, lines) in FamilyCards.PoolLines())
            if (lines.Any(line => Family.Read(card, line) is not null
                && SiblingOfDefinedCard(card, line) is { } sibling
                && (costs.Read(card, sibling) is not null || PaysRandomDiscard(card, sibling)
                    || AlternativeCastPriceInAGameTests.PlaysPrice(card, sibling))))
                data.Add(card.Name);
        return data;
    }

    [Fact]
    public void TheClaimedCardsAreExactlyThoseWithGames() =>
        Family.PlayedCards().Should().BeEquivalentTo(WithoutCycling().Select(row => (string)row[0])
            .Concat(WithTypecycling().Select(row => (string)row[0]))
            .Concat(((IEnumerable<object[]>)OtherRecipients()).Select(row => (string)row[0]))
            .Concat(((IEnumerable<object[]>)WithCycling()).Select(row => (string)row[0]))
            .Concat(((IEnumerable<object[]>)SplitSpells()).Select(row => (string)row[0]))
            .Concat(((IEnumerable<object[]>)WithCascade()).Select(row => (string)row[0]))
            .Concat(((IEnumerable<object[]>)WithDiscardCast()).Select(row => (string)row[0]))
            .Concat(CombatInstants().Select(row => (string)row[0]))
            .Concat(WithSelfCycleTrigger().Select(row => (string)row[0]))
            .Concat(((IEnumerable<object[]>)WithRequiredPayment()).Select(row => (string)row[0]))
            // Played paragraph by paragraph in SpellParagraphsInAGameTests, as LineGame says.
            .Concat(SpellParagraphsInAGameTests.Composed.Where(name => SpellParagraphsInAGameTests.DamagesThenExilesWithDelirium(name)
                || SpellParagraphsInAGameTests.DamagesThenCreatesARole(name)
                || SpellParagraphsInAGameTests.DamagesThenMayDiscard(name))));

    public static TheoryData<string> WithDiscardCast() => [.. Family.PlayedCards().Where(name =>
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        return PrintedLines.Of(card).Any(line => DiscardCastLineGames.IsIndependentPrice(card, line));
    })];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(WithDiscardCast))]
    public async Task TheSpellDealsItsPrintedCreatureDamageBesideItsDiscardPrice(string name)
    {
        await TargetedDamageSpellGame.Plays(name, Variant.Plain);
        using var floor = Table.SeatAtLeast(4);
        await TargetedDamageSpellGame.Plays(name, Variant.Plain);
    }

    public static TheoryData<string> WithCascade() => [.. Family.PlayedCards()
        .Where(name => CascadeKeywordProofTests.ReadsCascade(EmbeddedCardRepository.Shared.GetByName(name)!))];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(WithCascade))]
    public async Task TheSpellDealsItsPrintedCreatureDamageBesideCascade(string name)
    {
        await TargetedDamageSpellGame.Plays(name, Variant.Plain);
        using var floor = Table.SeatAtLeast(4);
        await TargetedDamageSpellGame.Plays(name, Variant.Plain);
    }

    public static TheoryData<string, int, string> CombatInstants() => new()
    {
        { "Arrows of Justice", 4, "{2}{R/W}" },
        { "Burning Oil", 3, "{1}{R}" },
        { "Cosmium Blast", 4, "{1}{W}" },
        { "Divine Arrow", 4, "{1}{W}" },
        { "Dragon's Presence", 5, "{2}{W}" },
        { "Gideon's Reproach", 4, "{1}{W}" },
        { "Hamato Ninpō", 4, "{1}{W}" },
        { "Impeccable Timing", 3, "{1}{W}" },
        { "Lens Flare", 5, "{4}{W}" },
        { "Righteous Blow", 2, "{W}" },
        { "Sandblast", 5, "{2}{W}" },
        { "Slash of Talons", 2, "{W}" },
        { "Wanderer's Intervention", 4, "{1}{W}" },
    };

    [Theory]
    [MemberData(nameof(CombatInstants))]
    public async Task TheInstantPaysItsPrintedCostAndDamagesItsCombatTarget(string name, int amount, string cost)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        (row.ManaCost, row.TypeLine).Should().Be((cost, "Instant"));
        TargetedDamageSpellGame.AmountOf(name).Should().Be(amount);
        NamedCardFactory.DeclaredDefinitionOf(name).Should().NotBeNull();
        await TargetedDamageSpellGame.Plays(name, Variant.Plain);
        await TargetedDamageSpellGame.Plays(name, Variant.ThreeSeats);
    }

    [Fact]
    public void TheTypecyclingCohortIncludesMarvelousMelee() =>
        WithTypecycling().Should().Contain(row => (string)row[0] == "Marvelous Melee");

    [Theory]
    [MemberData(nameof(WithTypecycling))]
    public async Task TheCardCanBeCastForDamageOrCycledToSearch(
        string name, int amount, string cost, bool instant, string cyclingCost)
    {
        await TheSpellPaysItsPrintedCostAndDamagesOnlyItsCreature(name, amount, cost, instant);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var keyword = PrintedKeywordLines.Parse(row.OracleText).Single(k => ZoneKeywords.Family(k.Name)?.Name == ZoneKeywords.Typecycling);
        var words = keyword.Name[..^CyclingQuality.Suffix.Length].Split(' ');
        var sought = ZoneKeywordLinesInAGameTests.CardOfType(words, name);
        foreach (var threeSeats in new[] { false, true })
        {
            using var game = new TestGame(alice: new(Deck: [name, "Steam Vents", sought]), carol: threeSeats ? new() : null);
            var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == name);
            var target = (Permanent)game.Place(threeSeats ? game.Carol : game.Bob, "Wall of Stone");
            game.Place(game.Alice, card, ZoneType.Hand);
            game.AddMana(game.Alice, SpellLines.Mana(cyclingCost));
            var cycles = game.Record<CardCycledEvent>();
            var hits = game.Record<DamageDealtEvent>();
            var casts = game.Record<SpellCastEvent>();

            game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(c => c.Name == sought));
            var cycling = card.Abilities.OfType<ActivatedAbility>()
                .Where(a => a.Definition is CyclingDef { Quality.Count: > 0 }).Should().ContainSingle().Which;
            (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
            game.Alice.ManaPool.IsEmpty.Should().BeTrue();
            (await game.CastAsync(game.Alice, card, target)).Should().BeFalse("the card was discarded");
            await game.ResolveAsync();

            cycles.Should().ContainSingle();
            game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be(sought);
            casts.Should().BeEmpty();
            hits.Should().BeEmpty();
        }
    }

    public static TheoryData<string, int, string, bool> WithSelfCycleTrigger()
    {
        var data = new TheoryData<string, int, string, bool>();
        foreach (var (card, lines) in FamilyCards.PoolLines())
        {
            if (!SelfCyclesEventGame.HasTypedFrame(card)) continue;
            foreach (var line in lines)
            {
                if (Family.Read(card, line) is not { } reading
                    || Family.DefineSpell(reading)?.Effect is not EffectDef.DealDamage { Amount: QuantityDef.Fixed damage })
                    continue;
                data.Add(card.Name, damage.Value, card.ManaCost!, LineText.IsA(card, "Instant"));
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(WithoutCycling))]
    [MemberData(nameof(WithSelfCycleTrigger))]
    public async Task TheSpellPaysItsPrintedCostAndDamagesOnlyItsCreature(string name, int amount, string cost, bool instant)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        Family.LinesOf(name).Should().ContainSingle();
        row.ManaCost.Should().Be(cost);
        LineText.IsA(row, "Instant").Should().Be(instant);
        var canTargetPlaneswalker = PrintedLines.Of(row).Any(line =>
            line.Text.Contains("damage to target creature or planeswalker", StringComparison.Ordinal));
        var expectedTarget = canTargetPlaneswalker
            ? new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Planeswalker)),
                1, 1, TargetRules.None) { Description = "target creature or planeswalker" }
            : TargetSpec.CreaturePermanent;

        foreach (var threeSeats in new[] { false, true })
        {
            using var game = new TestGame(alice: new(Deck: [name]), carol: threeSeats ? new() : null);
            var opponent = threeSeats ? game.Carol : game.Bob;
            var creature = (Permanent)game.Place(opponent, threeSeats ? "Grizzly Bears" : "Wall of Stone");
            var planeswalker = canTargetPlaneswalker ? (Permanent)await game.EnterAsync(opponent, "Karn Liberated") : null;
            var target = threeSeats && planeswalker is not null ? planeswalker : creature;
            var hitsPlaneswalker = ReferenceEquals(target, planeswalker);
            var initialLoyalty = planeswalker?.Counters.Count(CounterType.Loyalty) ?? 0;
            var lethal = amount >= (hitsPlaneswalker ? initialLoyalty : target.GetEffectiveToughness());
            var bystander = (Permanent)game.Place(game.Alice, "Wall of Stone");
            var targetRef = target.Ref;
            var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
            card.Name.Should().Be(name);
            card.ManaCost.ToString().Should().Be(cost);
            card.Owner.Should().BeSameAs(game.Alice);
            card.Controller.Should().BeSameAs(game.Alice);
            card.Definition.Should().NotBeNull("the deck builds this spell from its generated definition");
            var face = card.Definition!.Faces.Should().ContainSingle().Subject;
            face.Spell!.Targets.Should().Equal(expectedTarget);
            var damage = face.Spell.Effect is EffectDef.InsteadIf choice ? choice.Usually : face.Spell.Effect;
            damage.Should().Be(new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)));
            game.Place(game.Alice, card, ZoneType.Hand);
            game.SetTurn(opponent);
            var hits = game.Record<DamageDealtEvent>();
            var cycles = game.Record<CardCycledEvent>();
            var shuffles = game.Record<LibraryShuffledEvent>();
            var cycling = card.Abilities.OfType<ActivatedAbility>().SingleOrDefault(a => a.Definition is CyclingDef { Quality.Count: > 0 });
            var payment = ScenarioKit.SupplyPrintedCastCosts(game, game.Alice, row);
            game.AddMana(game.Alice, SpellLines.Mana(cost));

            if (!instant)
            {
                SpellLines.WasRefused(game, card, await game.CastAsync(game.Alice, card), "a sorcery waits for its controller's main phase (CR 307.1)");
                game.Alice.ManaPool.IsEmpty.Should().BeFalse();
                game.SetTurn(game.Alice);
            }

            (await game.CastAsync(game.Alice, card, target)).Should().BeTrue($"{name} is cast on a legal target (CR 115.1a)");
            var spell = game.Services.Stack.Top.Should().BeOfType<StackSpell>().Subject;
            spell.Program!.Origin.Should().Be(new SpellProgramOrigin(Face: face));
            spell.ChosenX.Should().BeNull();
            game.Alice.ManaPool.IsEmpty.Should().BeTrue("the cast paid the whole printed cost");
            hits.Should().BeEmpty("the spell has not resolved");
            if (cycling?.Definition is CyclingDef { Price: CostDef.Mana price })
            {
                game.AddMana(game.Alice, SpellLines.Mana(price.Cost));
                (await game.ActivateAsync(game.Alice, cycling)).Should().BeFalse("a spell on the stack is outside the hand");
            }
            var source = card.Ref;
            var history = game.Services.TurnState;
            var previous = history.DamageCount;
            await game.ResolveAsync();

            var request = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
            (request.Description, request.MinTargets, request.MaxTargets).Should().Be((expectedTarget.Description, 1, 1),
                "one permanent of a printed kind is chosen at casting (CR 601.2c)");
            List<object> candidates = planeswalker is null ? [creature, bystander] : [creature, bystander, planeswalker];
            if (payment is Permanent { } paid && paid.HasType(CardType.Creature)) candidates.Add(paid);
            request.LegalCandidates.Should().BeEquivalentTo(candidates);
            var hit = hits.Should().ContainSingle().Subject;
            (hit.SourceCard, hit.TargetCard, hit.Amount, hit.DamageType).Should().Be((card, target, amount, DamageType.Spell));
            history.DamageCount.Should().Be(previous + 1);
            history.WasDealtDamageBy(targetRef, source, combat: false).Should().BeTrue();
            target.Zone.Should().Be(lethal ? ZoneType.Graveyard : ZoneType.Battlefield);
            if (hitsPlaneswalker)
            {
                creature.MarkedDamage.Should().Be(0);
                if (!lethal) target.Counters.Count(CounterType.Loyalty).Should()
                    .Be(initialLoyalty - amount, "damage removes that much loyalty (CR 120.3c)");
            }
            else if (!lethal) target.MarkedDamage.Should().Be(amount);
            bystander.MarkedDamage.Should().Be(0);
            game.Players.Should().OnlyContain(seat => seat.LifeTotal == 20);
            cycles.Should().BeEmpty();
            shuffles.Should().BeEmpty();
            SpellLines.HasResolved(game, card, row);
        }
    }

    [Theory]
    [InlineData("Bathe in Dragonfire", 4, 3, false)]
    [InlineData("Bathe in Dragonfire", 4, 3, true)]
    [InlineData("Bombard", 4, 3, false)]
    [InlineData("Bombard", 4, 3, true)]
    [InlineData("Flame Slash", 4, 1, false)]
    [InlineData("Flame Slash", 4, 1, true)]
    [InlineData("Scorching Shot", 5, 2, false)]
    [InlineData("Scorching Shot", 5, 2, true)]
    [ExpectsRefusedAnswer(typeof(ChooseTargets))]
    public async Task TheSpellRefusesAPlayerOrAPlaneswalker_AndCanTargetItsCastersCreature(
        string name, int amount, int mana, bool planeswalker)
    {
        using var game = new TestGame();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var card = SpellLines.InHandWithItsMana(game, row);
        var own = (Permanent)game.Place(game.Alice, "Wall of Stone");
        object illegal = planeswalker ? await game.EnterAsync(game.Bob, "Karn Liberated") : game.Bob;

        SpellLines.WasRefused(game, card, await game.CastAsync(game.Alice, card, illegal), "the target must be a creature (CR 115.1a)");
        game.Alice.ManaPool.Total.Should().Be(mana);
        (await game.CastAsync(game.Alice, card, own)).Should().BeTrue();
        await game.ResolveAsync();
        own.MarkedDamage.Should().Be(amount);
    }

    [Fact]
    public async Task BathesOnlyTargetLeavesAndReturns_AndTheSpellDoesNotResolve()
    {
        using var game = new TestGame();
        var row = EmbeddedCardRepository.Shared.GetByName("Bathe in Dragonfire")!;
        var card = SpellLines.InHandWithItsMana(game, row);
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var original = wall.Ref;
        var hits = game.Record<DamageDealtEvent>();

        (await game.CastAsync(game.Alice, card, wall)).Should().BeTrue();
        game.Leave(wall, ZoneType.Hand);
        game.Enter(game.Bob, wall);
        await game.ResolveAsync();

        wall.Ref.Should().NotBe(original, "the returning creature is a new object (CR 400.7)");
        wall.MarkedDamage.Should().Be(0);
        hits.Should().BeEmpty("the spell's only target is illegal (CR 608.2b)");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task BathesDamageIsModifiedByPreventionAndReplacementInTheChosenOrder()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Bathe in Dragonfire")!;
        var marks = new List<int>();
        foreach (var pick in new[] { 0, 1 })
        {
            using var game = new TestGame();
            game.Place(game.Alice, "Furnace of Rath");
            var shield = new UnboundFinitePrevention(2);
            game.Services.Replacements.Register(shield);
            var card = SpellLines.InHandWithItsMana(game, row);
            var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
            var hits = game.Record<DamageDealtEvent>();
            game.Script(game.Bob).QueueReplacementOrder(pick);

            (await game.CastAsync(game.Alice, card, wall)).Should().BeTrue();
            shield.RemainingPool.Should().Be(2);
            await game.ResolveAsync();

            game.Script(game.Bob).ReplacementOrdersAsked.Should().ContainSingle();
            game.Script(game.Alice).ReplacementOrdersAsked.Should().BeEmpty();
            shield.RemainingPool.Should().Be(0);
            hits.Should().ContainSingle().Which.Amount.Should().Be(wall.MarkedDamage);
            marks.Add(wall.MarkedDamage);
            SpellLines.HasResolved(game, card, row);
        }
        marks.Should().BeEquivalentTo([4, 6], "the chooser applies prevention and doubling in either order (CR 120.4b, 616.1)");
    }
}
