using Majik.Core.Api.Tests.WholeCards;
using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(CombatRestrictionThisTurnFamily.FamilyName)]
[CatalogOwner(typeof(CombatRestrictionThisTurnFamily), "family:combat-restriction-this-turn",
    "row:f7865d7df2f2", "row:8359c5e85825", "row:0b0e7182767c", "row:f43700f5d0c7", "row:c202b6c0b9e6",
    "row:0d085fbc4382", "row:6894ad0d2c6a", "row:fe5a9f773c03", "row:8f93fda73c3d", "row:84ed966eef4f",
    "row:abdc6a540ee9", "row:835cdcdf793a", "row:ffb8ab336a61", "row:86615a408d5a", "row:1dfed1678d65",
    "row:c3fd8dde3fa0", "row:1403b65c3355", "row:af541b3e6e37", "row:e297d5d40b42", "row:e4455831ae99",
    "row:a0b23541df54", "row:059ed7a791a5", "row:1eb0a56b5e44", "row:52e962589b87", "row:0b0e08001a86",
    "row:92b584c01392", "row:0982bdf07a00", "row:a1ad19011500", "row:497ba448eb29", "row:b83a418f523b",
    "row:169f017279db", "row:3f270e40519f", "row:6cb3e2afc17b", "row:4aafe381ffef", "row:72cacb3fb164",
    "row:76f3209ab8f8", "row:4dcc38e331e1", "row:ba5f0575c61f", "row:d59adee8ba5d", "row:30d22cb2bc03",
    "row:f6de61e5ffca", "row:c6fd355340f3", "row:ecf0c20d15f2")]
[CatalogOwner(6236,
    "row:f438deb8a737", "row:11919ef17019", "row:fe2c52049fed", "row:703bf5360ea9", "row:c3b625f83dff",
    "row:bbaaf56fc0db", "row:de089fa21291", "row:76297aab62bf", "row:7009e7af43d9", "row:653e5f22aee0",
    "row:1e2461c74ab4", "row:0002100a4c01", "row:7ab4d9fa88d5", "row:1b0680afd725", "row:1091428677b7",
    "row:6dfac0479740", "row:e7099c970ddf", "row:d925edc44303", "row:6680585a2907", "row:c16d6777cab2",
    "row:07bd9bd4851d", "row:96a92d5176e6", "row:f2f8df92e05a")]
[CatalogOwner(6325, "row:3e78f5caf760", "row:db9ecd1bf012", "row:23ccf69ceef9", "row:526307876ab2", "row:b40281ee5e67")]
[CatalogOwner(typeof(CombatRestrictionThisTurnFamily), "row:403d2e718510", "row:da94f3ab73a7", "row:d6fedb1af51a")]
public sealed partial class CombatRestrictionProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + CombatRestrictionThisTurnFamily.FamilyName;
    private const string Partition = CombatRestrictionProof.Partition;
    private static readonly CombatRestrictionThisTurnFamily Family = new();
    private static readonly CombatRestrictionProof Proof = new();

    public static IPlaysLine LineGame => new CardLineGame(
        (name, lines) => name == "Blinding Flare"
            ? TargetSpellPriceInAGameTests.OwnPrice(name)
            : PlaysReboundPump(name)
            ? ReboundPump(name, lines)
            : lines.Any(IsGroundBlockRestriction)
                ? StormResolutionInAGameTests.PlaysGroundBlockRestriction(name)
                : lines.Any(IsCountedBlockRestriction)
                    ? CombatRestrictionSpellsInAGameTests.Play(name, Variant.Plain)
                    : lines.Any(IsSacrificeDamageRestriction)
                    ? PlaySacrificeDamageRestriction(name, lines)
                    : lines.Any(IsHasteAndUnblockableActivation)
                        ? PlayHasteAndUnblockableActivation(name, lines)
                        : Plays(name, Variant.Plain),
        canPlay: name => name == "Blinding Flare" || Proof.CardsIn(Partition).Contains(name) || Family.LinesOf(name).Any(IsGroundBlockRestriction)
            || Family.LinesOf(name).Any(IsCountedBlockRestriction) || Family.LinesOf(name).Any(IsSacrificeDamageRestriction)
            || Family.LinesOf(name).Any(IsHasteAndUnblockableActivation) || PlaysReboundPump(name) || PlaysCascadeBlockRestriction(name));

    private static bool IsCountedBlockRestriction(FoundLine line) =>
        line.Parameters == "spell;X target creatures can't block this turn.";

    private static bool IsGroundBlockRestriction(FoundLine line) =>
        line.Parameters == "spell;Target creature without flying can't block this turn.";

    private static bool PlaysCascadeBlockRestriction(string name) =>
        EmbeddedCardRepository.Shared.GetByName(name) is { } row && CascadeKeywordProofTests.ReadsCascade(row)
        && Family.LinesOf(name).Any(line => line.Parameters == "spell;Target creature can't block this turn.");

    /// <summary>Cards whose line does not hold yet, each value starting with its open item.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = ImmutableSortedDictionary<string, string>.Empty
        .WithComparers(StringComparer.Ordinal);

    public static TheoryData<string> Cards => new(Proof.CardsIn(Partition));

    /// <summary>The cards this slice makes playable: every printed line of each is now proved
    /// (<c>Majik-Gaming/majik#6234</c>).</summary>
    private static readonly string[] Unlocked =
    [
        "Access Tunnel", "Alchemist's Vial", "Amphin Pathmage", "Bola Warrior", "Cephalid Pathmage", "Chainwhip Cyclops",
        "Coralhelm Guide", "Crafty Pathmage", "Deserter's Disciple", "Dwarven Nomad", "Dwarven Warriors", "Eardrum Rattler",
        "Elvenking's Harper", "Escape Tunnel", "Ethereal Usher", "Goblin Rimerunner", "Goblin Smuggler", "Goblin Tunneler",
        "Grixis Battlemage", "Hall Monitor", "Jamuraan Lion", "Krark-Clan Ogre", "Lambholt Harrier", "Passwall Adept",
        "Pathmaker Initiate", "Ragged Playmate", "Rogue's Passage", "Sandstorm Verge", "Siegebreaker Giant",
        "Sneaking Guide", "Sower of Chaos", "Suspicious Bookcase", "Tawnos's Wand", "Thundersong Trumpeter",
        "Wormhole Serpent",
    ];

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheCardsThisSliceFinishesArePlayable(int seats) =>
        CardPlayability.RefusedIn(Unlocked, EmbeddedCardRepository.Shared, seats)
            .Select(refused => $"{refused.Name}: {refused.Reason}").Should().BeEmpty();

    public static TheoryData<string, string?, string?> Readings
    {
        get
        {
            var data = new TheoryData<string, string?, string?>();
            foreach (var reading in ProofRunner.For(Proof).Cases.Cast<LineReading>().Where(reading => Proof.PartitionOf(reading) == Partition))
                data.Add(reading.Parameters, reading.Self, reading.Rest);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Partition)]
    public Task EachReadingFromThePoolWorksInTheTypedFixture(string parameters, string? self, string? face) =>
        ProofRunner.For(Proof).Baseline(new LineReading(Family.Name, parameters, self, face));

    [Fact]
    public void EveryPrintedLineTheFamilyReadsRoundTripsThroughItsOwnFaceAndTypedFrame()
    {
        var actual = FamilyCards.PoolLines().SelectMany(row => row.Lines.Select(line =>
            (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(hit => hit.Reading is not null && Proof.PartitionOf(hit.Reading) == Partition).ToArray();
        output.WriteLine($"{actual.Length} lines on {actual.Select(hit => hit.Card.Name).Distinct().Count()} cards");
        // The pool survey of Majik-Gaming/majik#6234: 71 lines, one on each of 71 cards, and five more paid by tapping
        // permanents (Majik-Gaming/majik#6325). A card set that adds a line moves this.
        actual.Should().HaveCount(78);
        actual.Select(hit => hit.Card.Name).Should().OnlyHaveUniqueItems();
        var owned = CatalogOwnerAttribute.Discover([Family], [typeof(CombatRestrictionProofTests)]).Entries
            .Select(e => e.Key).Where(key => key.StartsWith("row:", StringComparison.Ordinal) && !SpellRows.Contains(key));
        var rows = actual.SelectMany(hit => RowNormaliser.Rows(hit.Line, [hit.Card.Name]))
            .Select(row => "row:" + RowNormaliser.RowId(row.Row)).Distinct();
        rows.Should().BeEquivalentTo(owned, "every activated row of #6234, and only those rows, must be read");
        foreach (var (card, line, found) in actual)
        {
            Family.TryRender(found!).Should().Be(line.RecordText, card.Name);
            Family.Uncite(Family.Cite(found!), card).Should().Be(found);
            var frame = Family.Define(found!);
            frame.Should().NotBeNull($"{card.Name} has a definition form");
            frame!.Value.Should().ContainSingle().Which.Should().Be(
                Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, card, out _));
        }
    }

    [Fact]
    public void TheManaOnlySelfRowStaysWithItsOwnItem()
    {
        var deferred = FamilyCards.PoolLines().SelectMany(row => row.Lines
            .Where(line => line.Text.EndsWith("This creature can't be blocked this turn.", StringComparison.Ordinal)
                && RowNormaliser.Rows(line, [row.Card.Name]).Any(r => RowNormaliser.RowId(r.Row) == "5589b6ca06ab"))
            .Select(line => (row.Card, Line: line))).ToArray();
        deferred.Should().HaveCount(12, "the separate row of #6101");
        foreach (var (card, line) in deferred)
        {
            Family.Read(card, line.RecordText).Should().BeNull(card.Name);
            CombatRestrictionThisTurnFamily.ReadFrame(card, line.Text).Should().BeNull(card.Name);
        }
    }

    // ── The per-card games. ──────────────────────────────────────────────

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task PrintedCards(string name) => Plays(name, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Partition)]
    public Task PlayedUnderAnotherController() => Proof.Sweep(Partition, Variant.ControlChange, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Partition)]
    public Task PlayedInAThreeSeatGame() => Proof.Sweep(Partition, Variant.ThreeSeats, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Partition)]
    public Task PlayedOnACopyOfTheSource() => Proof.Sweep(Partition, Variant.Copy, Plays, output);

    private static async Task Plays(string name, Variant variant)
    {
        if (PlaysCascadeBlockRestriction(name))
        {
            await CombatRestrictionSpellsInAGameTests.PlayCascadeBlockRestriction(name);
            return;
        }
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var readings = PrintedLines.Of(printed).Select(line => Family.Read(printed, line.RecordText)).OfType<LineReading>().ToArray();
        readings.Should().NotBeEmpty($"{name} has a line of the family");
        foreach (var reading in readings) await Plays(name, reading, variant);
    }

    private static async Task Plays(string name, LineReading reading, Variant variant)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        var subjectWords = CombatRestrictionProof.Subject(reading);
        var costs = CombatRestrictionProof.Costs(reading);
        Permanent source;
        Permanent? host = null;
        if (subjectWords == "enchanted creature")
        {
            host = CombatRestrictionGames.Match(game, foe, subjectWords);
            var original = table.Stage(name);
            original.AttachTo(host);
            source = variant == Variant.Plain ? original : table.TakeNow(original);
            source.AttachTo(host);
        }
        else source = table.Arrive(name);

        source.ClearSummoningSickness();
        if (source.IsTapped) source.Untap();
        // "Activate only as a sorcery" needs your turn (CR 602.5d); at three seats the harness starts on another player's.
        if (CombatRestrictionProof.Rider(reading) is not null) game.SetTurn(you);
        var frame = Family.Define(reading)!.Value[0];
        var ability = source.Abilities.OfType<ActivatedAbility>()
            .Should().ContainSingle(item => item.Label == Family.TryRender(reading), name).Which;
        if (ability.Definition is not null) ability.Definition.Should().Be(frame);

        var targets = subjectWords is not ("this" or "enchanted creature");
        Permanent subject;
        Permanent? miss = null;
        if (subjectWords == "this") subject = source;
        else if (host is not null) subject = host;
        else
        {
            var seat = CombatRestrictionGames.ControllerOf(subjectWords, you, foe);
            subject = CombatRestrictionGames.Match(game, seat, subjectWords);
            miss = CombatRestrictionGames.Miss(game, seat, subjectWords);
        }

        var bystander = (Permanent)game.Place(subject.Controller!, "Grizzly Bears");
        var picks = CombatRestrictionGames.Targets(game, subjectWords, subject);
        if (targets)
        {
            var candidates = TargetEvaluator.Candidates(ability.TargetRequests.Single().Spec, game.Context(you),
                new TargetChooser(you, source, X: costs.Contains("{X}", StringComparison.Ordinal) ? CombatRestrictionGames.ComparisonX : null));
            candidates.Should().Contain(subject, name);
            candidates.Should().NotContain(miss!, $"{name}: {subjectWords} does not allow {miss!.Name} (CR 601.2c)");
            if (subjectWords.StartsWith("another ", StringComparison.Ordinal)) candidates.Should().NotContain(source);
        }

        var expected = CombatRestrictionProof.Restrictions(CombatRestrictionProof.Verb(reading));
        var effects = game.Services.Effects;
        void Restricted(Permanent permanent, bool isRestricted)
        {
            foreach (var restriction in expected)
                effects.HasRestriction(permanent, restriction).Should().Be(isRestricted, $"{name}: {restriction} of {permanent.Name}");
        }

        Restricted(subject, false);
        var couldAttack = BlockLegality.CanAttack(subject, out _, effects);
        ability.IsSorcerySpeed.Should().Be(CombatRestrictionProof.Rider(reading) is not null);

        // A short pool pays nothing and puts nothing on the stack (CR 602.2b, 601.2h).
        if (!costs.Contains("{X}", StringComparison.Ordinal) && CombatRestrictionGames.ManaOf(costs) is { Length: > 0 } mana)
        {
            var isolate = source.Abilities.OfType<IManaAbility>().Any() && !source.IsTapped;
            if (isolate) source.Tap();
            CombatRestrictionGames.Fodder(game, you, costs);
            ManaPayment.Add(game, you, ManaPayment.Pay(mana, 0, 0).Units.Skip(1).ToArray());
            var pool = you.ManaPool;
            (await game.ActivateAsync(you, ability, targets ? [subject] : [])).Should().BeFalse($"{name} is short of mana");
            you.ManaPool.Should().Be(pool);
            game.Services.Stack.Count.Should().Be(0);
            you.EmptyManaPool();
            if (isolate) source.Untap();
        }
        else
        {
            CombatRestrictionGames.Fodder(game, you, costs);
        }

        CombatRestrictionGames.PayMana(game, you, costs);
        CombatRestrictionGames.AnnounceX(game, you, costs);
        // CR 701.26a: pay with the spare permanents so the restricted creature can still be offered as an attacker.
        if (frame is ActivatedAbilityDef activated && activated.Costs.OfType<CostDef.TapPermanents>().SingleOrDefault() is { } tap)
            game.Script(you).QueueChoice(candidates => candidates.Where(card => !ReferenceEquals(card, subject)).Take(tap.Count).ToArray());
        if (targets) game.Script(you).QueueTargets([.. picks]);
        (await game.ActivateAsync(you, ability)).Should().BeTrue($"{name} is activated");
        game.Services.Stack.Count.Should().Be(1);
        Restricted(subject, false);
        await game.ResolveAsync();

        you.ManaPool.Total.Should().Be(0);
        foreach (var pick in picks) Restricted(pick, true);
        Restricted(bystander, false);
        if (costs.Contains("{T}", StringComparison.Ordinal) && source.Zone == Zones.ZoneType.Battlefield) source.IsTapped.Should().BeTrue();
        if (costs.Contains("Sacrifice this", StringComparison.Ordinal)) source.Zone.Should().NotBe(Zones.ZoneType.Battlefield);

        // What the combat rules say of it: the offer, a hostile declaration and the bot's default.
        var other = game.Players.First(player => !ReferenceEquals(player, subject.Controller));
        var partner = (Permanent)game.Place(other, "Hill Giant");
        if (expected.Contains(CombatRestriction.CannotBeBlocked))
            CombatRestrictionGames.Offered(game, partner, subject).Should().BeFalse($"{name}: it can't be blocked (CR 509.1b)");
        if (expected.Contains(CombatRestriction.CannotBlock))
            CombatRestrictionGames.Offered(game, subject, partner).Should().BeFalse($"{name}: it can't block (CR 509.1b)");
        BlockLegality.CanAttack(subject, out _, effects).Should().Be(couldAttack && !expected.Contains(CombatRestriction.CannotAttack), name);
    }
}
