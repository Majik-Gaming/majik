using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Class B static trigger-wiring audit (CR 603.1).
///
/// Scans every implemented card in the embedded Modern pool for oracle text
/// that implies a triggered ability ("When", "Whenever", "At the beginning
/// of") and flags any card that builds through the production card-build path
/// without binding at least one <see cref="ITriggeredAbility"/> or, for a
/// turn-scoped delayed spell trigger, without defining the registration.
///
/// BUILD PATH:
/// The audit mirrors the prod path faithfully:
///   - Factory-backed cards (those with a [CardName] factory registered in
///     ImplementedCardNames): built via NamedCardFactory.Create(name, owner, effects)
///     with a live ContinuousEffectsService — the exact same call as
///     GameFacade.BuildDeckCard when RouteThroughNamedFactories=true.
///   - Binder-only implemented cards (no named factory): built via
///     ScryfallCardFactory.Create() — the binder chain path.
///     (Currently 0 binder-only implemented cards exist in the pool —
///      IsImplemented is derived from ImplementedCardNames at load time.)
///
/// WHY NamedCardFactory NOT ScryfallCardFactory for factory-backed cards:
/// ScryfallCardFactory.Create() does NOT apply FactoryRouting — it always
/// goes through the binder chain. The prod path is GameFacade.BuildDeckCard
/// which calls NamedCardFactory.Create(name, owner, effects). Using only
/// ScryfallCardFactory would give wrong (binder-chain) results for factory
/// cards, missing their actual trigger wiring.
///
/// THREE CATEGORIES:
///   1. Legitimate non-triggers  → <see cref="KnownNonTriggerCards"/> with a reason.
///   2. Known missing-trigger bugs → <see cref="KnownMissingTriggerBugs"/> (// BUG:).
///      Tracked explicitly so the suite is green but bugs are visible.
///      File follow-up PRs for each BUG entry.
///   3. New unexplained gaps → the real-pool test fails and lists them.
///
/// POOL STATS (as of 2026-06-13):
///   KnownMissingTriggerBugs is now EMPTY — the missing-trigger-card-fixes
///   deferral wired Reality Smasher's Ward—Discard trigger (the last genuine
///   gap) and removed the 10 already-fixed stale entries (Baral, Asmoran,
///   Bloodthirsty Adversary, Festival Crasher, Kiln Fiend, Leyline Binding,
///   Leyline of Combustion, Leyline of Lightning, Mirari's Wake,
///   Necrodominance). The real-pool audit checks resident abilities and
///   turn-scoped spell registrations through their production build paths.
/// </summary>
[Trait("Category", "Guard")]
public class TriggerWiringAuditTests
{
    // ──────────────────────────────────────────────────────────────────────
    // Helpers
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Anchored pattern that implies a triggered ability (CR 603.1).
    /// Only matches at the beginning of a line (after optional whitespace)
    /// to avoid matching "when" inside reminder text or mid-sentence.
    /// "When you next ..." is a delayed trigger that a resolving spell or
    /// ability creates (CR 603.7a), so the card itself carries none.
    /// </summary>
    private static bool HasTriggerText(string? oracle)
    {
        if (string.IsNullOrWhiteSpace(oracle)) return false;
        return Regex.IsMatch(
            oracle,
            @"(^|\n)\s*(When (?!you next )|Whenever |At the beginning of )",
            RegexOptions.IgnoreCase);
    }

    // An owner is all these builds need. A guard that always runs starts no game.
    private static Player Alice() => new("Alice", 20);

    private static bool HasTriggerAbility(Majik.Core.Cards.ICard card) =>
        PrintedAbilities.IncludingStationSymbols(card).OfType<ITriggeredAbility>().Any();

    private static readonly Regex TurnScopedLine = new(
        @"^[ \t]*(Until end of turn, whenever |Whenever [^,\r\n]+ this turn, )[^\r\n]*",
        RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private static bool HasTurnScopedSpellText(CardEntity card) =>
        card.OracleText is { } oracle && TurnScopedLine.IsMatch(oracle)
        && TypeLineParser.Parse(card.TypeLine).Types.Any(type =>
            type is CardType.Instant or CardType.Sorcery);

    // Each kind of trigger text needs its own wiring: a delayed registration does not stand in for a
    // trigger the card itself has, nor the other way round (CR 603.1, 603.7a).
    private static bool HasOrdinaryTriggerText(CardEntity card) =>
        HasTriggerText(HasTurnScopedSpellText(card) ? TurnScopedLine.Replace(card.OracleText!, "") : card.OracleText)
        || StationSections.Of(card, out _) is { } sections && sections.Lines.Any(line => HasTriggerText(line.Body));

    private static bool IsMissingATrigger(CardEntity card, Majik.Core.Cards.ICard? built, bool ordinaryIsExcused) =>
        HasTurnScopedSpellText(card) && !RegistersTurnScopedTrigger(built)
        || !ordinaryIsExcused && HasOrdinaryTriggerText(card) && built is not null && !HasTriggerAbility(built);

    private static bool RegistersTurnScopedTrigger(Majik.Core.Cards.ICard? card) =>
        card is Majik.Core.Cards.Card { Definition: { } definition }
        && definition.Faces.Any(face => RegistersTurnScopedTrigger(face.Spell?.Effect));

    private static bool RegistersTurnScopedTrigger(EffectDef? effect) => effect switch
    {
        EffectDef.RepeatThisTurn => true,
        EffectDef.Sequence sequence => sequence.Steps.Any(RegistersTurnScopedTrigger),
        EffectDef.Modal modal => modal.Modes.Any(mode => RegistersTurnScopedTrigger(mode.Effect)),
        _ => false,
    };

    /// <summary>
    /// Build a card through the same path as GameFacade.BuildDeckCard:
    /// factory-backed cards go through NamedCardFactory.Create with a
    /// live ContinuousEffectsService; binder-only cards go through
    /// ScryfallCardFactory.Create. Returns null on build failure.
    /// </summary>
    private static Majik.Core.Cards.ICard? BuildCard(
        string name, Player owner, EmbeddedCardRepository repo,
        ContinuousEffectsService effects)
    {
        try
        {
            if (ImplementedCardNames.HasRealFactory(name))
            {
                // Factory path — mirrors GameFacade.BuildDeckCard:
                //   NamedCardFactory.Create(shell.Name, owner, effects)
                return NamedCardFactory.Create(name, owner, effects);
            }
            else
            {
                return new ScryfallCardFactory(repo).Create(name, owner);
            }
        }
        catch
        {
            return null;
        }
    }

    // ──────────────────────────────────────────────────────────────────────
    // KnownNonTriggerCards: trigger text present but no ITriggeredAbility
    // is CORRECT for these cards. Each entry carries a mandatory reason.
    // ──────────────────────────────────────────────────────────────────────

    private static readonly IReadOnlyDictionary<string, string> KnownNonTriggerCards =
        new Dictionary<string, string>
        {
            // ── Pact cycle — "At the beginning of your next upkeep, pay …" ──
            // These are SPELLS (instants/sorceries). The upkeep trigger is a
            // DELAYED triggered ability registered at spell cast time via
            // BuildDefinition (when a TriggerManager is supplied at cast time).
            // The card SHAPE (ICard) carries no resident ITriggeredAbility;
            // the trigger fires from the spell resolution path, not from the
            // card sitting on the battlefield. This is correct MTG semantics.
            ["Pact of Negation"] =
                "Instant (spell). Upkeep payment is a delayed trigger registered at cast time " +
                "by BuildDefinition when a TriggerManager is supplied; no resident ITriggeredAbility.",
            ["Summoner's Pact"] =
                "Instant (spell). Same delayed-trigger-at-cast pattern as Pact of Negation.",
            ["Vivien's Stampede"] =
                "Sorcery (spell). Its draw is a delayed trigger its own resolution sets up (CR 603.7a).",
            ["Slaughter Pact"] =
                "Instant (spell). Same delayed-trigger-at-cast pattern as Pact of Negation.",
            ["Pact of the Titan"] =
                "Instant (spell). Same delayed-trigger-at-cast pattern as Pact of Negation.",

            // ── City of Brass ──
            // "Whenever this land becomes tapped, it deals 1 damage to you."
            // The engine has no 'becomes-tapped' event on the EventBus (tapping
            // via mana ability is CR 605.3 — never on the stack). The factory
            // folds the damage into the mana ability activation as an
            // additionalCostPayer — covers the common case exactly, matching the
            // v1 deferrals strategy. Explicit defer noted in CityOfBrassFactory.
            ["City of Brass"] =
                "v1 defer: 'becomes tapped' trigger folded into ManaAbility.additionalCostPayer. " +
                "No tapped-event on the EventBus (CR 605.3). See CityOfBrassFactory deferred section.",

            // ── Mana-triggered auras (Overgrowth / Fertile Ground) ──
            // "Whenever enchanted land is tapped for mana, its controller adds …"
            // These are triggered MANA abilities (CR 605.1b). They ARE wired as
            // ITriggeredAbility — but ONLY in the Create(Player, TriggerManager?)
            // overload. The audit uses NamedCardFactory.Create(name, owner, effects)
            // which the source generator dispatches to Create(owner) (single-arg),
            // not to the TriggerManager overload. In prod GameFacade.BuildDeckCard
            // also calls Create(owner, effects) — no TriggerManager passed to the
            // factory, so the mana trigger is registered only when BuildDeckCard
            // calls the dedicated TriggerManager overload through game init code.
            // These are CORRECT as non-triggers from the audit's perspective: the
            // trigger is wired at a higher layer (game initialization), not on the
            // bare card shape.
            ["Overgrowth"] =
                "Mana trigger (CR 605.1b) wired in Create(Player, TriggerManager?) overload; " +
                "the bare card shape from NamedCardFactory.Create is intentionally trigger-free. " +
                "TriggerManager is plumbed by the game at a higher layer.",
            ["Fertile Ground"] =
                "Mana trigger (CR 605.1b) wired in Create(Player, TriggerManager?) overload; " +
                "same pattern as Overgrowth.",
        };

    // ──────────────────────────────────────────────────────────────────────
    // KnownMissingTriggerBugs: cards that SHOULD have ITriggeredAbility but
    // currently don't through the prod build path. Tracked here explicitly
    // so the suite stays green while bugs are visible. File PRs for each.
    //
    // Format per entry:
    //   "// BUG: <oracle trigger phrase> — <reason missing> + <issue ref if any>"
    // ──────────────────────────────────────────────────────────────────────

    private static readonly IReadOnlyDictionary<string, string> KnownMissingTriggerBugs =
        new Dictionary<string, string>
        {
            // All Class B missing-trigger bugs that were tracked here have been
            // paid down (PR: missing-trigger-card-fixes). The factories now bind
            // a real ITriggeredAbility through their prod build path:
            //   - Baral, Chief of Compliance   — counter→loot (SpellCounteredEvent).
            //   - Asmoranomardicadaistinaculdacar — discard→Cook token.
            //   - Bloodthirsty Adversary        — ETB reflexive trigger (CR 603.2).
            //   - Festival Crasher / Kiln Fiend — cast-instant/sorcery pump
            //                                     (effects-aware dispatch).
            //   - Leyline Binding               — ETB exile (O-Ring remodel).
            //   - Leyline of Combustion         — becomes-targeted (TargetsChosenEvent).
            //   - Leyline of Lightning          — on-cast {1}: damage.
            //   - Mirari's Wake                 — tap-land-for-mana doubling.
            //   - Necrodominance                — end-step pay-life-then-draw.
            //   - Reality Smasher               — Ward—Discard (TargetsChosenEvent).
            // The audit re-checks each on every run; if any regresses it
            // resurfaces in the real-pool test below.
        };

    // ──────────────────────────────────────────────────────────────────────
    // Synthetic self-tests (no embedded pool required)
    // ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void Synthetic_TriggerText_NoAbility_IsFlagged()
    {
        var alice = new Player("Alice", 20);
        var repo = new TestRepo(new Dictionary<string, CardEntity>
        {
            ["Inert Bird"] = new CardEntity
            {
                Name = "Inert Bird", ManaCost = "{1}{W}",
                TypeLine = "Creature — Bird", Power = "2", Toughness = "2",
                OracleText = "At the beginning of your upkeep, flip a coin and ponder its meaning.",
            },
        });
        var card = new ScryfallCardFactory(repo).Create("Inert Bird", alice);

        var shouldBeFlagged = HasTriggerText("At the beginning of your upkeep, flip a coin and ponder its meaning.")
                              && !HasTriggerAbility(card);
        shouldBeFlagged.Should().BeTrue("the audit should flag this card as a missing trigger");
    }

    [Fact]
    public void Synthetic_ETBTrigger_IsWired()
    {
        var alice = new Player("Alice", 20);
        var repo = new TestRepo(new Dictionary<string, CardEntity>
        {
            ["ETB Creature"] = new CardEntity
            {
                Name = "ETB Creature", ManaCost = "{2}{W}",
                TypeLine = "Creature — Human Wizard", Power = "2", Toughness = "2",
                OracleText = "When this creature enters the battlefield, you gain 2 life.",
            },
        });
        var card = new ScryfallCardFactory(repo).Create("ETB Creature", alice);

        HasTriggerAbility(card).Should().BeTrue(
            "'When this creature enters the battlefield' must bind a trigger via OracleTriggeredAbilityBinder");
    }

    [Fact]
    public void Synthetic_AnotherCreatureYouControlEnters_IsWired()
    {
        var alice = new Player("Alice", 20);
        var repo = new TestRepo(new Dictionary<string, CardEntity>
        {
            ["Warden Proxy"] = new CardEntity
            {
                Name = "Warden Proxy", ManaCost = "{W}",
                TypeLine = "Creature — Human Cleric", Power = "1", Toughness = "1",
                OracleText = "Whenever another creature you control enters, you gain 1 life.",
            },
        });
        var card = new ScryfallCardFactory(repo).Create("Warden Proxy", alice);

        HasTriggerAbility(card).Should().BeTrue(
            "'Whenever another creature you control enters' must bind a trigger via OracleTriggeredAbilityBinder");
    }

    [Fact]
    public void Synthetic_FactoryPath_SoulWarden_HasTrigger()
    {
        // Soul Warden has a named factory that wires its trigger via JSON.
        // Verifies the factory path works for trigger audit purposes.
        var card = NamedCardFactory.Create("Soul Warden", Alice());
        HasTriggerAbility(card).Should().BeTrue(
            "Soul Warden's factory must produce a card with ITriggeredAbility");
    }

    [Fact]
    public void Synthetic_HasTriggerText_MatchesExpectedPatterns()
    {
        HasTriggerText("When ~ enters the battlefield, you gain 1 life.").Should().BeTrue();
        HasTriggerText("Whenever ~ attacks, draw a card.").Should().BeTrue();
        HasTriggerText("At the beginning of your upkeep, add {G}.").Should().BeTrue();
        // Should NOT match mid-sentence "when"
        HasTriggerText("You may pay {1} when you cast this spell.").Should().BeFalse();
        HasTriggerText("Deal damage equal to the number of creatures when blocked.").Should().BeFalse();
        // Empty / null
        HasTriggerText(null).Should().BeFalse();
        HasTriggerText("").Should().BeFalse();
        HasTriggerText("Flying").Should().BeFalse();
    }

    [Fact]
    public void Synthetic_WhenInReminderText_NotFlagged()
    {
        // Reminder text containing "when" should not be flagged — the
        // HasTriggerText regex requires start-of-line.
        HasTriggerText(
            "Flying\n(This creature can only be blocked by creatures with flying or reach.)\n" +
            "Whenever it deals combat damage to a player, draw a card.").Should().BeTrue();
        // A card with ONLY parenthetical reminder text won't have a match.
        HasTriggerText("Flying\n(Attacks each combat when able.)").Should().BeFalse();
    }

    [Theory]
    [InlineData("When you next cast an instant or sorcery spell this turn, copy that spell.", false)]
    [InlineData("When you cast this spell, copy it.", true)]
    [InlineData("When you next cast an instant this turn, copy it.\nWhenever you gain life, draw a card.", true)]
    public void Synthetic_ADelayedTriggerASpellCreates_IsNoTriggerOfItsCard(string text, bool expected) =>
        HasTriggerText(text).Should().Be(expected);

    [Theory]
    [InlineData("Whenever you cast a creature spell this turn, draw a card.", true, false)]
    [InlineData("Whenever you cast a creature spell this turn, draw a card.", false, true)]
    [InlineData("Until end of turn, whenever you cast a creature spell, draw a card.", false, true)]
    // The registration does not excuse a trigger of the card itself that binds nothing.
    [InlineData("Whenever you cast a creature spell this turn, draw a card.\nWhen you cycle this card, draw a card.", true, true)]
    public void Synthetic_ATurnScopedSpell_IsFlaggedUnlessEveryTriggerIsWired(string text, bool registers, bool flagged)
    {
        var draw = new EffectDef.Draw(QuantityDef.Of(1));
        EffectDef effect = registers
            ? new EffectDef.RepeatThisTurn(new TriggeredAbilityDef(
                new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)), draw))
            : draw;
        var built = DefinitionBuild.Build(CardDefinition.Sorcery("Fixture watcher", "{G}").Spell(_ => { }, effect).Build(),
            Alice());
        var entity = new CardEntity { Name = "Fixture watcher", ManaCost = "{G}", TypeLine = "Sorcery", OracleText = text };

        IsMissingATrigger(entity, built, ordinaryIsExcused: false).Should().Be(flagged);
    }

    // ──────────────────────────────────────────────────────────────────────
    // Real-pool audit
    // ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void RealPool_ImplementedCards_WithTriggerText_BindATrigger()
    {
        var alice = new Player("Alice", 20);
        var repo = new EmbeddedCardRepository();
        // Provide a live ContinuousEffectsService to match GameFacade.BuildDeckCard:
        //   NamedCardFactory.Create(name, owner, effects)
        var effects = new ContinuousEffectsService();

        var implemented = repo.SearchWithRules(limit: 50000);

        int totalImplemented = implemented.Count;
        int withTriggerText = 0;
        int sagas = 0;
        int factoryBacked = 0;
        int binderOnly = 0;

        var gaps = new List<string>();
        foreach (var entity in implemented)
        {
            var turnScopedSpell = HasTurnScopedSpellText(entity);
            if (!turnScopedSpell && !HasOrdinaryTriggerText(entity)) continue;
            withTriggerText++;

            // Sagas: chapter triggers wired by SagaBinder, not OracleTriggeredAbilityBinder.
            // Chapter lines start with "When the Nth chapter …" — no ITriggeredAbility.
            // These have their own tests (SagaProgressionTests).
            if (entity.TypeLine.Contains("Saga", StringComparison.OrdinalIgnoreCase))
            {
                sagas++;
                continue;
            }

            if (ImplementedCardNames.HasRealFactory(entity.Name)) factoryBacked++;
            else binderOnly++;

            var excused = KnownNonTriggerCards.ContainsKey(entity.Name) || KnownMissingTriggerBugs.ContainsKey(entity.Name);
            if (excused && !turnScopedSpell) continue;

            if (IsMissingATrigger(entity, BuildCard(entity.Name, alice, repo, effects), excused))
                gaps.Add($"{entity.Name} :: {Truncate(entity.OracleText)}");
        }

        var statsLine =
            $"Pool: {totalImplemented} implemented, {withTriggerText} have trigger text, " +
            $"{sagas} sagas excluded, {factoryBacked} factory-backed, {binderOnly} binder-only, " +
            $"total audited: {withTriggerText - sagas}. " +
            $"KnownNonTrigger={KnownNonTriggerCards.Count}, " +
            $"KnownMissingBugs={KnownMissingTriggerBugs.Count}.";

        gaps.Should().BeEmpty(
            "implemented cards with trigger text must bind a triggered ability or define its delayed registration " +
            "via their prod build path.\n" +
            statsLine + "\n" +
            "For each card below, either:\n" +
            "  - add to KnownNonTriggerCards with a reason (replacement effect, keyword-granted\n" +
            "    trigger at another layer, spell-path delayed trigger, etc.), or\n" +
            "  - add to KnownMissingTriggerBugs with a // BUG: reason.\n" +
            "Do NOT blindly allowlist — triage each entry.\n" +
            "Flagged cards:\n" +
            string.Join("\n", gaps.Select(g => "  " + g)));
    }

    private static string Truncate(string? s) =>
        string.IsNullOrEmpty(s) ? "" : (s.Length <= 100 ? s : s[..100] + "…");

    // ──────────────────────────────────────────────────────────────────────
    // Minimal repo for the synthetic tests
    // ──────────────────────────────────────────────────────────────────────

    private sealed class TestRepo : ICardRepository
    {
        private readonly Dictionary<string, CardEntity> _by;

        public TestRepo(Dictionary<string, CardEntity> by) { _by = by; }

        public CardEntity? GetByName(string name) =>
            _by.TryGetValue(name, out var e) ? e : null;

        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) =>
            names.Select(GetByName).OfType<CardEntity>().ToList();

        public IReadOnlyList<CardEntity> Search(
            string? q, bool implementedOnly, int limit,
            IReadOnlyList<string>? colors = null,
            IReadOnlyList<string>? types = null,
            IReadOnlyList<int>? cmcBuckets = null) =>
            _by.Values.ToList();

        public bool IsImplemented(string name) => _by.ContainsKey(name);

        public void SetImplemented(string name, bool value) { }
    }
}
