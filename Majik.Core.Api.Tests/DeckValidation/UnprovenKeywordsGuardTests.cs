using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Game;
using Majik.Core.Rules;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckValidation;

/// <summary>
/// #3963 — printed keywords with no proof that the engine enforces them (they
/// may work). A card snapshot
/// lists them in <see cref="CardSnapshotDto.UnprovenKeywords"/>, never in
/// <see cref="CardSnapshotDto.Keywords"/>, so the client can tell a working
/// proven keyword from printed text. Cards are built the way a game builds its deck
/// cards (<see cref="GameBuilder"/>, which also records the printed
/// flashback, suspend and spectacle costs).
/// </summary>
[Trait("Category", "Guard")]
public class UnprovenKeywordsGuardTests(ITestOutputHelper output)
{
    private static readonly EmbeddedCardRepository Repo = new();
    private const string LegacyFile = "Majik.Core.Api.Tests/DeckValidation/UnprovenKeywordsGuardTests.cs";
    private const string DeckExample = """unproven.deck | ["Generous Ent","Forestcycling"] | null | #4990""";
    private const string CastExample = "unproven.cast | Cabal Therapy | null | #4795";
    private const string EnforcementRow =
        "Majik.Core/Abilities/keyword-enforcement.tsv. Row: Flying | combat | 70 (use tabs between fields).";

    /// <summary>On a validated deck: "Card|keyword" → the open item that makes
    /// it work. Shrink-only.</summary>
    private static readonly IReadOnlyDictionary<string, string> KnownOnValidatedDecks =
        GuardExpectations.Reasons("unproven.deck", DeckKey);

    private static string DeckKey(string key)
    {
        var (card, keyword) = GuardExpectations.Pair(key);
        return $"{card}|{keyword}";
    }

    internal static ICard BuildLive(string name)
    {
        var shell = DeckCardShellBuilder.Build(Repo.GetByName(name)
            ?? throw new InvalidOperationException($"no card named {name}"));
        var game = GameBuilder.Build(new GameSetup(
            [new SeatSetup("Alice", [shell]), new SeatSetup("Bob", [])], Repo,
            new GameOptions { RouteThroughNamedFactories = true }));
        return game.Players[0].Zones.Library.GetCards().Single();
    }

    private static IReadOnlyList<string> UnprovenOf(string name)
    {
        using var scope = CastingRestrictions.PushScope();
        using var activation = ActivatedAbilityRestrictions.PushScope();
        return StateSnapshotter.SplitKeywords(BuildLive(name)).Unproven;
    }

    [Fact]
    public void TheValidatedDecks_UnprovenKeywords_AreEachTiedToAnOpenItem()
    {
        var found = DeckValidation.Decks
            .SelectMany(deck => DeckValidation.Cards(deck).Distinct(StringComparer.Ordinal)
                .SelectMany(card => UnprovenOf(card).Select(k => (deck, card, k))))
            .ToList();
        foreach (var (deck, card, k) in found) output.WriteLine($"NOT ENFORCED {deck}: {card} — {k}");
        var keys = found.Select(x => $"{x.card}|{x.k}").Distinct().ToList();

        GuardExpectations.OnlyShrinks("unproven.deck", KnownOnValidatedDecks, LegacyFile,
            nameof(KnownOnValidatedDecks), DeckExample, DeckKey);
        var fixture = GuardExpectations.Format("unproven.deck", DeckExample);
        keys.Except(KnownOnValidatedDecks.Keys).Should().BeEmpty(
            $"a validated deck's printed keyword either works or is tied to an open item that makes it work. {fixture}");
        KnownOnValidatedDecks.Keys.Except(keys).Should().BeEmpty($"a keyword that now works leaves the shrink-only list. {fixture}");
    }

    /// <summary>
    /// Every keyword in every row of <see cref="KeywordEnforcement.Rows"/> has
    /// a real-game test that plays a card's keyword through that row's
    /// mechanism and checks the effect (<see cref="ProvesKeywordMechanismAttribute"/>),
    /// and the classifier gives that card's keyword that mechanism. A keyword
    /// added to a row without its own test fails here (#4020: a row is not
    /// proven by one of its keywords).
    /// </summary>
    [Fact]
    public void EveryKeywordInEveryRow_HasARealGameTest_OnACardItEnforces()
    {
        var proofs = Proofs();
        foreach (var (test, proof) in proofs) output.WriteLine($"PROOF {proof.Mechanism}: {proof.Card} {proof.Keyword} — {test}");

        KeywordEnforcement.Rows.Keys.Should().BeEquivalentTo(KeywordEnforcement.Mechanisms.Keys, "each mechanism has a row");
        var proven = proofs.Select(p => (p.Proof.Mechanism, Keyword: KeywordEnforcement.Family(p.Proof.Keyword))).ToHashSet();
        var unproven = KeywordEnforcement.Rows
            .SelectMany(r => r.Value.Select(k => (Mechanism: r.Key, Keyword: k)))
            .Where(x => !proven.Any(p => p.Mechanism == x.Mechanism && string.Equals(p.Keyword, x.Keyword, StringComparison.OrdinalIgnoreCase)))
            .Select(x => $"{x.Mechanism}: {x.Keyword}")
            .ToList();
        unproven.Should().BeEmpty("every keyword in a row has a real-game proof through that row's mechanism, or leaves the row. " + EnforcementRow);
        proofs.Select(p => p.Proof.Mechanism).Except(KeywordEnforcement.Mechanisms.Keys).Should().BeEmpty(
            "a proof names a listed mechanism");
        using var scope = CastingRestrictions.PushScope();
        using var activation = ActivatedAbilityRestrictions.PushScope();
        foreach (var (test, proof) in proofs)
        {
            KeywordEnforcement.EnforcedBy(BuildLive(proof.Card), proof.Keyword).Should().Be(proof.Mechanism,
                $"{test} proves {proof.Card}'s {proof.Keyword} through that mechanism, which needs its row in {EnforcementRow}");
        }
    }

    /// <summary>The guard bites: a keyword added to a row with no test of its
    /// own, such as banding, is reported.</summary>
    [Fact]
    public void AKeywordWithNoProof_WouldBeReported()
    {
        var proven = Proofs().Select(p => KeywordEnforcement.Family(p.Proof.Keyword)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        proven.Should().NotContain("Banding");
        KeywordEnforcement.Rows.Values.SelectMany(k => k).Should().NotContain("Banding");
    }

    /// <summary>Instants and sorceries that print a cast-option keyword but
    /// have no spell definition: the game never offers any cast of them, so
    /// the keyword is listed as unproven (the #4020 ruling). Shrink-only; each
    /// names the open item.</summary>
    private static readonly IReadOnlyDictionary<string, string> CastOptionOnASpellWithNoDefinition =
        GuardExpectations.Reasons("unproven.cast");

    /// <summary>
    /// #4020 review: a cast-option keyword (flashback, suspend, spectacle) is
    /// read from the same printed cost the cast options are built from
    /// (<see cref="Majik.Core.Costs.PrintedCastCosts"/>), and the option is
    /// only ever offered when the spell itself can be cast: every implemented
    /// instant or sorcery whose cast-option keyword is listed as proven has a
    /// spell definition, or is on the shrink-only list.
    /// </summary>
    [Fact]
    public void ACastOptionKeyword_ListedAsProven_IsOnASpellTheGameCanCast()
    {
        var detached = GameBuilder.BuildDetached("Alice", "Bob");
        var owner = detached.Players[0];
        var resolver = SpellDefinitionResolverFactory.Create(Repo, detached.Services)!;
        var found = new List<string>();
        var wronglyProven = new List<string>();
        using var scope = CastingRestrictions.PushScope();
        using var activation = ActivatedAbilityRestrictions.PushScope();
        foreach (var name in ImplementedCardNames.All.Order(StringComparer.Ordinal))
        {
            if (Repo.GetByName(name) is not { } entity) continue;
            if (!entity.TypeLine.Contains("Instant", StringComparison.Ordinal) && !entity.TypeLine.Contains("Sorcery", StringComparison.Ordinal)) continue;
            var card = BuildLive(name);
            var castOption = card.Abilities.OfType<KeywordAbility>()
                .Where(k => KeywordEnforcement.Rows[KeywordEnforcement.CastOption].Contains(KeywordEnforcement.Family(k.Keyword), StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (castOption.Count == 0) continue;
            SpellDefinition? definition;
            try { definition = resolver(card, owner, null); }
            catch (InvalidOperationException) { definition = null; }
            if (definition is not null) continue;
            found.Add(name);
            foreach (var k in castOption)
                if (KeywordEnforcement.EnforcedBy(card, k.Keyword) is { } mechanism)
                    wronglyProven.Add($"{name}: {k.Keyword} is classified {mechanism}");
        }
        wronglyProven.Should().BeEmpty("a cast option on a spell the game cannot cast is not proven");
        foreach (var name in found) output.WriteLine($"NO DEFINITION: {name}");

        GuardExpectations.OnlyShrinks("unproven.cast", CastOptionOnASpellWithNoDefinition, LegacyFile,
            nameof(CastOptionOnASpellWithNoDefinition), CastExample);
        var fixture = GuardExpectations.Format("unproven.cast", CastExample);
        found.Except(CastOptionOnASpellWithNoDefinition.Keys).Should().BeEmpty(
            $"a spell with a cast option and no definition is listed with its open item. {fixture}");
        CastOptionOnASpellWithNoDefinition.Keys.Except(found).Should().BeEmpty($"a spell that can now be cast leaves the shrink-only list. {fixture}");
    }

    /// <summary>#4020 ruling — each spell on the list shows its cast-option
    /// keyword as unproven in the snapshot, not as a keyword.</summary>
    [Theory]
    [InlineData("Cabal Therapy", "Flashback")]
    public void ACastOptionOnASpellTheGameCannotCast_IsListedUnproven(string name, string keyword)
    {
        CastOptionOnASpellWithNoDefinition.Should().ContainKey(name, GuardExpectations.Format("unproven.cast", CastExample));
        using var scope = CastingRestrictions.PushScope();
        using var activation = ActivatedAbilityRestrictions.PushScope();
        var (enforced, unproven) = StateSnapshotter.SplitKeywords(BuildLive(name));

        unproven.Should().Contain(keyword, "the game offers no cast of the spell, so its cast option is not proven");
        enforced.Should().NotContain(keyword);
    }

    private static List<(string Test, ProvesKeywordMechanismAttribute Proof)> Proofs() =>
        typeof(UnprovenKeywordsGuardTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            .Where(m => m.GetCustomAttributes(typeof(FactAttribute), inherit: false).Length > 0)
            .SelectMany(m => m.GetCustomAttributes(typeof(ProvesKeywordMechanismAttribute), inherit: false)
                .Cast<ProvesKeywordMechanismAttribute>().Select(a => (Test: $"{m.DeclaringType!.Name}.{m.Name}", Proof: a)))
            .ToList();

    /// <summary>
    /// Keywords the reviewer found listed as enforced without a proven
    /// mechanism (#4020 review): each is listed as unproven.
    /// Fertile Ground is an unproved Aura, and Amalia's ward does not trigger (#3967).
    /// </summary>
    [Theory]
    [InlineData("Fertile Ground", "Enchant")]
    [InlineData("Amalia Benavides Aguirre", "Ward")]
    public void AKeywordNoProvenMechanismEnforces_IsListedAsUnproven(string card, string keyword)
    {
        var (enforced, unproven) = Split(card);
        enforced.Should().NotContain(k => k.StartsWith(keyword, StringComparison.OrdinalIgnoreCase));
        unproven.Should().Contain(k => k.StartsWith(keyword, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Batterskull", "Living weapon")]
    [InlineData("Barbed Batterfist", "For Mirrodin!")]
    [InlineData("Blue Mage's Cane", "Job select")]
    public void EquipmentEntryKeyword_IsListedAsEnforced(string card, string keyword)
    {
        var (enforced, unproven) = Split(card);
        enforced.Should().Contain(keyword);
        unproven.Should().NotContain(keyword);
    }

    [Fact]
    public void DefinedReboundIsListedAsEnforced()
    {
        var (enforced, unproven) = Split("Faithless Salvaging");
        enforced.Should().Contain("Rebound");
        unproven.Should().NotContain("Rebound");
    }

    [Fact]
    public void DefinedStormIsListedAsEnforced()
    {
        var (enforced, unproven) = Split("Stormscale Scion");
        enforced.Should().Contain("Storm");
        unproven.Should().NotContain("Storm");
    }

    private static (IReadOnlyList<string> Enforced, IReadOnlyList<string> Unproven) Split(string name)
    {
        using var scope = CastingRestrictions.PushScope();
        using var activation = ActivatedAbilityRestrictions.PushScope();
        return StateSnapshotter.SplitKeywords(BuildLive(name));
    }

    /// <summary>The class inventory: implemented cards with a printed keyword
    /// no proven mechanism enforces (#3996). Output only.</summary>
    [Fact]
    public void Inventory_ImplementedCardsWithAKeywordNotShownToWork()
    {
        var byKeyword = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var cards = 0;
        var labelled = 0;
        foreach (var name in ImplementedCardNames.All.Order(StringComparer.Ordinal))
        {
            if (Repo.GetByName(name) is null) continue;
            cards++;
            var unproven = UnprovenOf(name);
            if (unproven.Count > 0) labelled++;
            foreach (var k in unproven)
            {
                var key = System.Text.RegularExpressions.Regex.Replace(k, @" \d+$", "");
                if (!byKeyword.TryGetValue(key, out var list)) byKeyword[key] = list = new();
                list.Add(name);
            }
        }
        output.WriteLine($"CLASS implemented cards {cards}; with a printed keyword no proven mechanism enforces {labelled}");
        foreach (var (k, list) in byKeyword.OrderByDescending(p => p.Value.Count))
            output.WriteLine($"  {k} {list.Count}: {string.Join(", ", list.Take(8))}");
        cards.Should().BeGreaterThan(1000, "the scan must reach the class");
    }
}
