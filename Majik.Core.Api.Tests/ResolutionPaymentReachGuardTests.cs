using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #3952 — every implemented card in the class "a player is asked to pay a
/// cost while a spell or ability resolves" (the inventory read from the card
/// data, <see cref="ResolutionPaymentClassGuardTests.Inventory"/>) reaches the
/// shared payment in a real game: the deck-built card is cast, played,
/// activated or attacked with, and the payer is seen to be offered the cost
/// (a yes/no naming the card and what happens otherwise), paying from
/// untapped lands. A card whose file merely mentions the helper does not
/// count: an instant bound by a plain counter template counters outright and
/// never asks (Logic Knot before #3952's rework).
/// <para>
/// Each card has a scenario below, or is in <see cref="NotReached"/> with the
/// reason (shrink-only). A card added to the inventory fails until one or the
/// other is written.
/// </para>
/// </summary>
[Trait("Category", "Guard")]
public sealed class ResolutionPaymentReachGuardTests
{
    /// <summary>Shrink-only: inventory cards not proven to reach the helper, and why.</summary>
    private static readonly Dictionary<string, string> NotReached = new(StringComparer.Ordinal)
    {
        ["Amalia Benavides Aguirre"] = "ward is printed but no ward trigger is built (#3967)",
        ["Conspiracy Theorist"] = "its attack trigger (pay {1} and discard, draw) is not built (#3968)",
        ["Asmoranomardicadaistinaculdacar"] = "the wording is an alternative cost of casting it, not a payment during resolution",
        ["Necrodominance"] = "pays any amount of life (the player chooses the amount), not a fixed cost (#3992)",
        ["Galvanic Discharge"] = "pays energy, not a cost the shared payment carries yet (#3992)",
        ["Glint-Sleeve Siphoner"] = "pays energy, not a cost the shared payment carries yet (#3992)",
        ["Guide of Souls"] = "pays energy, not a cost the shared payment carries yet (#3992)",
        ["Harnessed Lightning"] = "pays energy, not a cost the shared payment carries yet (#3992)",
        ["Static Prison"] = "pays energy, not a cost the shared payment carries yet (#3992)",
        ["Voltaic Brawler"] = "pays energy, not a cost the shared payment carries yet (#3992)",
        ["Wrath of the Skies"] = "pays energy, not a cost the shared payment carries yet (#3992)",
        ["Snowfall"] = "its separate cumulative upkeep line is unproved; the mana trigger and its spend restriction are tested",
        ["Pact of Negation"] = "the Pacts' delayed upkeep trigger is not created in a game (#3538, #4032)",
        ["Pact of the Titan"] = "the Pacts' delayed upkeep trigger is not created in a game (#3538, #4032)",
        ["Slaughter Pact"] = "the Pacts' delayed upkeep trigger is not created in a game (#3538, #4032)",
        ["Summoner's Pact"] = "the Pacts' delayed upkeep trigger is not created in a game (#3538, #4032)",
    };

    private static readonly System.Text.RegularExpressions.Regex SharedMayPay =
        new(@"you may (?:pay (?:(?:\{[^}]+\})+|\d+ life)|tap (?:an|another|[a-z]+(?: other)?) untapped [^.]+ you control)\. If you do,");

    /// <summary>The whole-card games play the shared payment and its result (CR 118.12, 702.21a).</summary>
    private static bool PlayedWhole(string card, List<string> kinds)
    {
        if (!CardRecords.All.TryGetValue(card, out var record)) return false;
        var lines = record.Lines.Where(line => line.Line > 0).ToArray();
        if (kinds.Contains("cumulative-upkeep"))
            return kinds.All(kind => PlayedPaymentLines(lines, kind));

        var proofs = lines.SelectMany(line => line.ProvedBy);
        return kinds switch
        {
            ["echo"] => proofs.Any(proof => proof.StartsWith(CardRecords.FamilyProofPrefix + "echo(", StringComparison.Ordinal)),
            ["unless-pays"] => proofs.Any(proof =>
                proof.StartsWith(CardRecords.FamilyProofPrefix + "triggered(watched-event;", StringComparison.Ordinal)
                && proof.Contains("^ sacrifice ", StringComparison.Ordinal)
                && proof.Contains(" unless you pay {", StringComparison.Ordinal)),
            ["may-pay"] => SharedMayPay.IsMatch(Printed.GetByName(card)?.OracleText ?? "")
                && lines.All(line => line.ProvedBy.Any(proof => proof.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal))),
            ["ward"] => Printed.GetByName(card) is { } row && PrintedManaWardLineGames.Selects(row)
                && proofs.Any(proof =>
                    proof.StartsWith(CardRecords.FamilyProofPrefix + PrintedManaWardFamily.FamilyName + "(", StringComparison.Ordinal)),
            _ => false,
        };
    }

    private static bool PlayedPaymentLines(CardRecordLine[] lines, string kind)
    {
        var family = kind switch
        {
            "cumulative-upkeep" => CumulativeUpkeepKeywordFamily.FamilyName,
            "unless-pays" => AttackTaxFamily.FamilyName,
            _ => null,
        };
        if (family is null) return false;

        // A card can have both upkeep and attack taxes. Each printed payment needs its own proof.
        var paymentLines = lines.Where(line => ResolutionPaymentClassGuardTests.KindsOf(line.Text).Contains(kind)).ToArray();
        return paymentLines.Length > 0 && paymentLines.All(line => line.ProvedBy.Any(proof =>
            proof.StartsWith(CardRecords.FamilyProofPrefix + family + "(", StringComparison.Ordinal)));
    }

    private static readonly string[] AliceLands =
        ["Mountain", "Forest", "Forest", "Plains", "Swamp", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"];

    private static readonly string[] BobLands =
        ["Island", "Island", "Island", "Island", "Plains", "Mountain", "Wastes", "Wastes"];

    /// <summary>The scenario per card: plays a real game and returns the table
    /// and the predicate that recognises the offer made to the payer (Alice).</summary>
    private static readonly Dictionary<string, Func<Task<(LiveTable T, Func<PromptDto, bool>? Offer)>>> Scenarios = Build();

    private static Dictionary<string, Func<Task<(LiveTable, Func<PromptDto, bool>?)>>> Build()
    {
        var s = new Dictionary<string, Func<Task<(LiveTable, Func<PromptDto, bool>?)>>>(StringComparer.Ordinal);

        // Counter-unless spells: Bob counters Alice's spell.
        foreach (var c in new[]
                 {
                     "Censor", "Daze", "Dazzling Denial", "Flusterstorm", "Geistlight Snare", "Izzet Charm", "Logic Knot",
                     "Mana Leak", "Mana Tithe", "Metallic Rebuke", "Miscalculation", "Mystical Dispute",
                     "No More Lies", "Quench", "Spectral Denial", "Spell Pierce", "Spell Stutter", "Stubborn Denial",
                 })
            s[c] = () => CounterSpell(c, "Shock");
        s["Spectral Interference"] = () => CounterSpell("Spectral Interference", "Grizzly Bears");
        foreach (var (name, kinds) in ResolutionPaymentClassGuardTests.Inventory())
        {
            if (!kinds.Contains("counter-unless") || s.ContainsKey(name)
                || NamedCardFactory.DeclaredDefinitionOf(name) is not { } declared
                || !declared.Faces.Any(face => CounterSpellGame.OffersCounterPayment(face.Spell?.Effect))) continue;
            var text = EmbeddedCardRepository.Shared.GetByName(name)?.OracleText ?? "";
            var target = CounterSpellGame.WitnessForPrinted(text)
                ?? throw new InvalidOperationException($"No opposing spell for {name}'s payment game.");
            s[name] = name == "Frightful Delusion" ? () => FrightfulDelusionPayment(pay: true) : () => CounterSpell(name, target);
        }

        // Counter-unless abilities.
        s["Cursecatcher"] = () => CounterAbility("Cursecatcher");
        s["Mausoleum Wanderer"] = () => CounterAbility("Mausoleum Wanderer");
        // The offer names the source of the ability: the Wizard token.
        s["Mage's Attendant"] = async () =>
        {
            var (t, _) = await MagesAttendant();
            return (t, p => p.YesNoView!.Question.StartsWith("Wizard Token: pay {1}", StringComparison.Ordinal));
        };
        s["Unsettled Mariner"] = () => AliceShocks(bob: new Seat(Battlefield: ["Unsettled Mariner"]), target: t => t.Bob.Id);

        // Ward: Alice targets Bob's creature.
        foreach (var c in new[]
                 {
                     "Cackling Prowler", "Hulking Raptor", "Kappa Cannoneer", "Patchwork Automaton",
                     "Sedgemoor Witch", "Sire of Seven Deaths", "Spinewoods Armadillo", "Tolarian Terror", "Valgavoth, Terror Eater",
                 })
            s[c] = () => AliceShocks(new Seat(Battlefield: [c]), t => t.In(t.Bob, ZoneType.Battlefield, c).InstanceId,
                alice: new Seat(Hand: ["Shock", "Grizzly Bears"],
                    Battlefield: [.. AliceLands, "Grizzly Bears", "Grizzly Bears", "Grizzly Bears"]));

        // A creature that counters what aims at it unless {2} is paid (CR 118.12a).
        foreach (var c in new[] { "Diffusion Sliver", "Frost Titan" })
            s[c] = () => AliceShocks(new Seat(Battlefield: [c]), t => t.In(t.Bob, ZoneType.Battlefield, c).InstanceId);

        // Echo, and the lands that are sacrificed unless their controller pays.
        s["Mogg War Marshal"] = () => AliceCasts("Mogg War Marshal", maxTurns: 3);
        foreach (var c in new[] { "Gateway Plaza", "Rupture Spire", "Transguild Promenade" })
            s[c] = () => AlicePlaysLand(c, battlefield: ["Wastes"]);

        // Bob's spell wakes the Apparition and gives it the upkeep ability (CR 113.2c, 603.2).
        s["Veiled Apparition"] = () => Play(
            new Seat(Battlefield: ["Veiled Apparition", "Island", "Island"]), new Seat(Hand: ["Ornithopter"]),
            _ => null, bobScript: t =>
            {
                var spell = t.In(t.Bob, ZoneType.Hand, "Ornithopter");
                return _ => !t.AliceTurn && t.IsMain && t.StackCount == 0 && spell.Zone == ZoneType.Hand
                    ? LiveTable.Cast(spell) : null;
            }, maxTurns: 3);

        // The granted upkeep trigger's source is the artifact that has it (CR 113.7).
        s["Kataki, War's Wage"] = async () =>
        {
            var (t, _) = await Play(new Seat(Battlefield: ["Kataki, War's Wage", "Witch's Oven", .. AliceLands]),
                new Seat(), _ => null, maxTurns: 3);
            return (t, p => p.YesNoView!.Question.StartsWith("Witch's Oven: pay {1}", StringComparison.Ordinal));
        };

        foreach (var (granter, bearer, price) in new[]
                 {
                     ("Aura Flux", "Glorious Anthem", 2),
                     ("Energy Flux", "Darksteel Ingot", 2),
                     ("Magus of the Tabernacle", "Grizzly Bears", 1),
                     ("Pendrell Mists", "Grizzly Bears", 1),
                 })
            s[granter] = async () =>
            {
                var (t, _) = await Play(new Seat(Battlefield: [bearer, .. AliceLands]),
                    new Seat(Battlefield: [granter]), _ => null);
                return (t, p => p.YesNoView!.Question.StartsWith($"{bearer}: pay {{{price}}}", StringComparison.Ordinal));
            };

        // Attack taxes (CombatFlow asks, the same yes/no and mana prompt).
        foreach (var c in new[]
                 {
                     "Archon of Absolution", "Baird, Steward of Argive", "Collective Restraint", "Ghostly Prison",
                     "Propaganda", "Sphere of Safety", "Windborn Muse",
                 })
            s[c] = async () =>
            {
                var (t, _) = await Play(new Seat(Battlefield: ["Grizzly Bears", .. AliceLands]),
                    new Seat(Battlefield: [c, "Plains"]), // a basic land type, for a domain tax
                    _ => null, setup: t => t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId));
                return (t, p => p.YesNoView!.Question.Contains("Grizzly Bears"));
            };

        // The active player can pay life in both printed forms of the upkeep choice.
        foreach (var c in new[] { "Blood Clock", "Umbilicus" })
            s[c] = async () =>
            {
                var (t, _) = await Play(new Seat(), new Seat(Battlefield: [c]), _ => null);
                return (t, p => p.YesNoView!.Question.StartsWith($"{c}: pay 2 life", StringComparison.Ordinal));
            };

        // May-pay triggers.
        s["Lightning Rift"] = () => AliceCycles(battlefield: ["Lightning Rift"]);
        s["Bloodthirsty Adversary"] = () => AliceCasts("Bloodthirsty Adversary", battlefield: ["Mountain", "Mountain", "Mountain"]);
        s["Chaos Spewer"] = () => ChaosSpewerPayment(pay: true);
        s["Dance of the Dead"] = () => AliceCasts("Dance of the Dead", graveyard: ["Grizzly Bears"], maxTurns: 3,
            target: t => t.In(t.Alice, ZoneType.Graveyard, "Grizzly Bears").InstanceId);
        s["Eldrazi Obligator"] = () => AliceCasts("Eldrazi Obligator", bob: new Seat(Battlefield: ["Grizzly Bears"]));
        s["Frenzied Goblin"] = () => Play(
            new Seat(Battlefield: ["Frenzied Goblin", .. AliceLands]), new Seat(Battlefield: ["Grizzly Bears"]),
            _ => null, setup: t => t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Frenzied Goblin").InstanceId));
        s["Hellkite Charger"] = () => Play(
            new Seat(Battlefield: ["Hellkite Charger", .. Enumerable.Repeat("Mountain", 7)]), new Seat(),
            _ => null, setup: t => t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Hellkite Charger").InstanceId));
        foreach (var c in new[] { "Horizon Spellbomb", "Nihil Spellbomb", "Origin Spellbomb" })
            s[c] = () => AliceActivates(c, battlefield: [c]);
        s["Krenko, Baron of Tin Street"] = () => AliceActivates("Nihil Spellbomb", battlefield: ["Krenko, Baron of Tin Street", "Nihil Spellbomb"]);
        s["Leyline of Lightning"] = () => AliceCasts("Grizzly Bears", battlefield: ["Leyline of Lightning"]);
        s["Leyline Tyrant"] = LeylineTyrantPayment;
        s["Mana Vault"] = ManaVaultPayment;
        s["Mentor of the Meek"] = () => AliceCasts("Grizzly Bears", battlefield: ["Mentor of the Meek"]);
        s["Mishra's Self-Replicator"] = () => AliceCasts("Ornithopter", battlefield: ["Mishra's Self-Replicator"]);
        s["Seer's Sundial"] = () => AlicePlaysLand("Wastes", battlefield: ["Seer's Sundial", "Wastes", "Wastes", "Wastes"]);
        s["Spit Flame"] = () => AliceCasts("Dragon Whelp", battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"],
            graveyard: ["Spit Flame"]);
        s["Zoraline, Cosmos Caller"] = () => AliceCasts("Zoraline, Cosmos Caller", battlefield: ["Plains", "Swamp"], graveyard: ["Grizzly Bears"]);
        return s;
    }

    public static TheoryData<string> Cards()
    {
        var d = new TheoryData<string>();
        foreach (var c in Scenarios.Keys.OrderBy(k => k, StringComparer.Ordinal)) d.Add(c);
        return d;
    }

    [Fact]
    public void EveryCardInTheInventory_HasAScenario_OrIsListed()
    {
        var kinds = ResolutionPaymentClassGuardTests.Inventory();
        var inventory = kinds.Keys.ToHashSet(StringComparer.Ordinal);

        inventory.Except(Scenarios.Keys).Except(NotReached.Keys).Where(card => !PlayedWhole(card, kinds[card])).Should().BeEmpty(
            "every implemented card in the class is proven to reach the shared payment in a real game, or is listed with the reason");
        Scenarios.Keys.Intersect(NotReached.Keys).Should().BeEmpty("a card is proven or listed, not both");
        NotReached.Keys.Concat(Scenarios.Keys).Except(inventory).Should().BeEmpty(
            "the lists are shrink-only: a card no longer in the inventory leaves them");
    }

    [MemberData(nameof(Cards))]
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task TheCard_ReachesTheSharedPayment_InARealGame(string card)
    {
        var (t, offer) = await Scenarios[card]();
        List<PromptDto> asked;
        lock (t.Prompts)
            asked = t.Prompts.Where(p => p.PlayerId == t.Alice.Id && p.YesNoView is not null).ToList();
        var match = offer ?? (p => p.YesNoView!.SourceCardName == card || p.YesNoView.Question.StartsWith(card + ":", StringComparison.Ordinal));

        asked.Should().Contain(p => match(p),
            $"{card}'s payment is offered to the payer, who can pay it from untapped lands (CR 118.3, 605.3a); "
            + $"questions asked: [{string.Join(" | ", asked.Select(p => p.YesNoView!.Question))}]; "
            + $"problems: [{string.Join(" | ", t.Problems)}]; "
            + $"trace: [{Trace(t)}]");
    }

    // The printed amount, read here independently of the engine's parser.
    private static readonly System.Text.RegularExpressions.Regex PrintedUnlessPays = new(
        @"unless its controller pays \{(\d+)\}(?! for each)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static readonly Majik.Core.CardData.EmbeddedCardRepository Printed = new();

    /// <summary>The counter-unless spells with a scenario whose text prints a
    /// fixed amount ("pays {N}"; Logic Knot's and Spectral Denial's {X} aside).</summary>
    public static TheoryData<string> CounterUnlessSpells()
    {
        var d = new TheoryData<string>();
        foreach (var name in Scenarios.Keys.Where(HasFixedSpellPrice).Order(StringComparer.Ordinal)) d.Add(name);
        return d;
    }

    private static bool HasFixedSpellPrice(string name) =>
        Printed.GetByName(name) is { TypeLine: var type, OracleText: { } text }
        && (type.Contains("Instant") || type.Contains("Sorcery")) && PrintedUnlessPays.IsMatch(text);

    /// <summary>
    /// #3952 — a named counter-unless definition asks exactly the amount its
    /// card prints (Quench asked {1} for a printed {2}): the payer's question in
    /// a real game names "pay {N}" with N read from the printed text. In these
    /// scenarios the caster controls no Faerie or Bird and no creature, so the
    /// first printed amount is the one that applies.
    /// </summary>
    [MemberData(nameof(CounterUnlessSpells))]
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task ACounterUnlessSpell_AsksThePrintedAmount_InARealGame(string card)
    {
        var printed = int.Parse(PrintedUnlessPays.Match(Printed.GetByName(card)!.OracleText!).Groups[1].Value);
        var (t, _) = await Scenarios[card]();
        List<string> asked;
        lock (t.Prompts)
            asked = t.Prompts.Where(p => p.PlayerId == t.Alice.Id && p.YesNoView is not null)
                .Select(p => p.YesNoView!.Question).ToList();

        asked.Should().Contain(q => q.StartsWith($"{card}: pay {{{printed}}} or ", StringComparison.Ordinal),
            $"{card} prints \"unless its controller pays {{{printed}}}\" (CR 118.12); questions asked: [{string.Join(" | ", asked)}]");
    }

    /// <summary>An optional payment's question says what the payment buys, as
    /// printed after "If you do," (not "run its effect").</summary>
    [Fact]
    public async Task EldraziObligator_AsksToPay_ForWhatThePaymentBuys()
    {
        var (t, _) = await Scenarios["Eldrazi Obligator"]();
        List<string> asked;
        lock (t.Prompts)
            asked = t.Prompts.Where(p => p.PlayerId == t.Alice.Id && p.YesNoView is not null).Select(p => p.YesNoView!.Question).ToList();
        asked.Should().Contain("Eldrazi Obligator: pay {1}{C} to gain control of target creature until end of turn, untap that creature, and it gains haste until end of turn?");
    }

    [Fact]
    public void TheCounterUnlessAmountCheck_CoversEveryFixedAmountSpell()
    {
        var expected = ResolutionPaymentClassGuardTests.Inventory()
            .Where(card => card.Value.Contains("counter-unless") && HasFixedSpellPrice(card.Key))
            .Select(card => card.Key);
        Scenarios.Keys.Where(HasFixedSpellPrice).Should().BeEquivalentTo(expected);
    }

    private static string Trace(LiveTable t)
    {
        List<PromptDto> all;
        lock (t.Prompts) all = t.Prompts.ToList();
        string Zone(Majik.Core.Players.Player p) =>
            $"{p.Name} bf={string.Join(",", p.Zones.Battlefield.GetCards().Select(c => c.Name))} gy={string.Join(",", p.Zones.Graveyard.GetCards().Select(c => c.Name))} hand={string.Join(",", p.Zones.Hand.GetCards().Select(c => c.Name))}";
        return string.Join(" ; ", all.Where(p => !p.ExpectedKinds.SequenceEqual(new[] { "PassPriorityCommand" }) && !(p.ExpectedKinds.Count > 0 && p.ExpectedKinds[0] == "PassPriorityCommand" && p.YesNoView is null && !p.ExpectedKinds.Contains("ActivateAbilityCommand"))).Take(40).Select(p =>
                   $"{(p.PlayerId == t.Alice.Id ? "A" : "B")}:{string.Join("/", p.ExpectedKinds)}:{p.YesNoView?.Question}:abil={p.LegalActions?.ActivatableAbilities.Count}"))
               + " || " + Zone(t.Alice) + " || " + Zone(t.Bob);
    }

    // ------------------------------------------------------------------
    // Scenario shapes
    // ------------------------------------------------------------------
    [Fact]
    public async Task ChaosSpewerDeclinesAndBlights() => await ChaosSpewerPayment(pay: false);

    [Fact]
    public async Task FrightfulDelusionDeclinesAndStillDiscards() => await FrightfulDelusionPayment(pay: false);

    private static async Task<(LiveTable, Func<PromptDto, bool>?)> FrightfulDelusionPayment(bool pay)
    {
        const string counter = "Frightful Delusion";
        const string creature = "Grizzly Bears";
        const string discard = "Wastes";
        var result = await CounterSpell(counter, creature, pay, discard);
        result.Item1.In(result.Item1.Alice, pay ? ZoneType.Battlefield : ZoneType.Graveyard, creature).Should().NotBeNull();
        result.Item1.In(result.Item1.Alice, ZoneType.Graveyard, discard).Should().NotBeNull();
        return result;
    }

    private static async Task<(LiveTable, Func<PromptDto, bool>?)> ChaosSpewerPayment(bool pay)
    {
        const string name = "Chaos Spewer";
        var (table, _) = await Play(new Seat(Hand: [name],
                Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain", "Hill Giant"]), new Seat(),
            t => t.InMain(() => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, name))),
            setup: t =>
            {
                t.YesNoAnswer = pay;
                t.PreferTargets.Add(t.In(t.Alice, ZoneType.Battlefield, "Hill Giant").InstanceId);
            });
        bool Offer(PromptDto prompt) => prompt.YesNoView?.Question == "Chaos Spewer: pay {2} or put 2 -1/-1 counters on a creature you control?";
        table.Problems.Should().BeEmpty();
        table.Prompts.Where(Offer).Should().ContainSingle();
        var creatures = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().ToArray();
        creatures.Sum(card => card.Counters.Count(Majik.Core.Counters.CounterType.MinusOneMinusOne)).Should().Be(pay ? 0 : 2);
        creatures.OfType<Land>().Count(land => land.IsTapped).Should().Be(pay ? 5 : 3);
        return (table, Offer);
    }

    private static async Task<(LiveTable, Func<PromptDto, bool>?)> ManaVaultPayment()
    {
        const string name = "Mana Vault";
        // CR 502.3, 605.3a. Tap the Vault for mana and pay from lands at the next upkeep.
        var (table, _) = await Play(
            new Seat(Battlefield: [name, "Wastes", "Wastes", "Wastes", "Wastes"]), new Seat(),
            t => t.InMain(() => new ActivateManaAbilityCommand(t.In(t.Alice, ZoneType.Battlefield, name).InstanceId, "C")),
            maxTurns: 3);

        table.Problems.Should().BeEmpty();
        var vault = table.In(table.Alice, ZoneType.Battlefield, name);
        table.Prompts.Should().Contain(p => p.ManaPayment != null && p.ManaPayment.SourceCardId == vault.InstanceId);
        table.Alice.Zones.Battlefield.GetCards().OfType<Land>().Count(l => l.IsTapped).Should().Be(4);
        return (table, p => p.YesNoView!.SourceCardName == name && p.YesNoView.Question.Contains("{4}"));
    }

    private static async Task<(LiveTable, Func<PromptDto, bool>?)> LeylineTyrantPayment()
    {
        const string name = "Leyline Tyrant";
        var (table, _) = await Play(
            new Seat(Hand: ["Terminate"], Battlefield: [name, "Swamp", "Mountain", "Mountain", "Mountain"]),
            new Seat(),
            t => t.InMain(() => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Terminate"))),
            setup: t =>
            {
                t.XAnswer = 2;
                t.PreferTargets.Add(t.In(t.Alice, ZoneType.Battlefield, name).InstanceId);
                t.PreferTargets.Add(t.Bob.Id);
            });

        table.Problems.Should().BeEmpty();
        table.Bob.LifeTotal.Should().Be(18);
        var tyrant = table.In(table.Alice, ZoneType.Graveyard, name);
        table.Prompts.Should().Contain(prompt => prompt.ManaPayment != null
            && prompt.ManaPayment.SourceCardId == tyrant.InstanceId);
        return (table, p => p.YesNoView!.Question == $"{name}: pay any amount of {{R}} to deal that much damage to any target?");
    }

    private static async Task<(LiveTable, Func<PromptDto, bool>?)> Play(
        Seat alice, Seat bob, Func<LiveTable, Func<PromptDto, GameCommand?>?> aliceScript,
        Func<LiveTable, Func<PromptDto, GameCommand?>>? bobScript = null, Action<LiveTable>? setup = null, int maxTurns = 1)
    {
        var t = LiveTable.Create(alice, bob);
        t.YesNoAnswer = true;
        setup?.Invoke(t);
        var a = aliceScript(t) ?? (_ => null);
        await t.RunAsync(a, bobScript?.Invoke(t), maxTurns);
        return (t, null);
    }

    /// <summary>Alice casts <paramref name="spell"/>; Bob answers with <paramref name="counter"/> targeting it.</summary>
    private static Task<(LiveTable, Func<PromptDto, bool>?)> CounterSpell(string counter, string spell,
        bool pay = true, string? spare = null)
    {
        var cast = false;
        var answered = false;
        var modal = NamedCardFactory.DeclaredDefinitionOf(counter)?.Faces[0].Spell?.Effect as EffectDef.Modal;
        return Play(
            new Seat(Hand: spare is null ? [spell] : [spell, spare], Battlefield: AliceLands),
            new Seat(Hand: [counter], Battlefield: [.. BobLands, "Forest", "Swamp"]),
            t => _ =>
            {
                if (cast || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
                cast = true;
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, spell));
            },
            t => _ =>
            {
                if (answered || !t.AliceTurn || t.StackCount != 1) return null;
                answered = true;
                t.PreferTargets.Clear();
                if (t.Facade.LiveStack.TopEntryId is { } top) t.PreferTargets.Add(top);
                return LiveTable.Cast(t.In(t.Bob, ZoneType.Hand, counter));
            },
            setup: t =>
            {
                t.YesNoAnswer = pay;
                t.XAnswer = 2;
                if (modal is not null)
                    t.ModeAnswer = Enumerable.Range(0, modal.Modes.Count)
                        .Single(index => CounterSpellGame.OffersCounterPayment(modal.Modes[index].Effect));
            });
    }

    /// <summary>Alice casts Shock; Bob activates <paramref name="permanent"/>'s
    /// ability targeting it.</summary>
    private static Task<(LiveTable, Func<PromptDto, bool>?)> CounterAbility(string permanent)
    {
        var cast = false;
        var answered = false;
        return Play(
            new Seat(Hand: ["Shock"], Battlefield: AliceLands),
            new Seat(Battlefield: [permanent, .. BobLands]),
            t => _ =>
            {
                if (cast || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
                cast = true;
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Shock"));
            },
            t => p =>
            {
                if (answered || !t.AliceTurn || t.StackCount != 1) return null;
                var id = t.In(t.Bob, ZoneType.Battlefield, permanent).InstanceId;
                if (p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == id) is not { } ability) return null;
                answered = true;
                t.PreferTargets.Clear();
                if (t.Facade.LiveStack.TopEntryId is { } top) t.PreferTargets.Add(top);
                return new ActivateAbilityCommand(id, ability.AbilityId);
            });
    }

    /// <summary>Bob casts Mage's Attendant on his turn; Alice then casts Shock
    /// at him, and Bob activates the Wizard token's ability targeting it.</summary>
    private static Task<(LiveTable, Func<PromptDto, bool>?)> MagesAttendant()
    {
        var bobCast = false;
        var aliceCast = false;
        var answered = false;
        Guid? Wizard(LiveTable t) => t.Bob.Zones.Battlefield.GetCards()
            .FirstOrDefault(c => c.Name != "Mage's Attendant" && !c.HasType(Majik.Core.Cards.Types.CardType.Land))?.InstanceId;
        return Play(
            new Seat(Hand: ["Shock"], Battlefield: AliceLands),
            new Seat(Hand: ["Mage's Attendant"], Battlefield: BobLands),
            t => _ =>
            {
                if (aliceCast || t.AliceTurn || t.StackCount > 0 || Wizard(t) is null) return null;
                aliceCast = true;
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Shock"));
            },
            t => p =>
            {
                if (t.AliceTurn) return null;
                if (!bobCast && t.IsMain && t.StackCount == 0)
                {
                    bobCast = true;
                    return LiveTable.Cast(t.In(t.Bob, ZoneType.Hand, "Mage's Attendant"));
                }
                if (answered || !aliceCast || t.StackCount != 1 || Wizard(t) is not { } wizard) return null;
                if (p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == wizard) is not { } ability) return null;
                answered = true;
                t.PreferTargets.Clear();
                if (t.Facade.LiveStack.TopEntryId is { } top) t.PreferTargets.Add(top);
                return new ActivateAbilityCommand(wizard, ability.AbilityId);
            },
            maxTurns: 2);
    }

    /// <summary>Alice casts Shock at <paramref name="target"/>.</summary>
    private static Task<(LiveTable, Func<PromptDto, bool>?)> AliceShocks(Seat bob, Func<LiveTable, Guid> target, Seat? alice = null)
    {
        var cast = false;
        return Play(
            alice ?? new Seat(Hand: ["Shock"], Battlefield: AliceLands),
            bob,
            t => _ =>
            {
                if (cast || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
                cast = true;
                t.PreferTargets.Add(target(t));
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Shock"));
            });
    }

    private static Task<(LiveTable, Func<PromptDto, bool>?)> AliceCasts(
        string spell, string[]? battlefield = null, string[]? graveyard = null, Seat? bob = null, int maxTurns = 1,
        Func<LiveTable, Guid>? target = null)
    {
        var cast = false;
        return Play(
            new Seat(Hand: [spell], Battlefield: [.. battlefield ?? [], .. AliceLands], Graveyard: graveyard),
            bob ?? new Seat(),
            t => _ =>
            {
                if (cast || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
                cast = true;
                if (target is not null) t.PreferTargets.Add(target(t));
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, spell));
            },
            maxTurns: maxTurns);
    }

    private static Task<(LiveTable, Func<PromptDto, bool>?)> AliceCycles(string[] battlefield)
    {
        var cycled = false;
        return Play(
            new Seat(Hand: ["Remote Isle"], Battlefield: [.. battlefield, .. AliceLands]),
            new Seat(),
            t => _ =>
            {
                if (cycled || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
                cycled = true;
                var isle = t.In(t.Alice, ZoneType.Hand, "Remote Isle");
                var cycling = isle.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>()
                    .Single(a => a is not Majik.Core.Abilities.IManaAbility);
                return new ActivateAbilityCommand(isle.InstanceId, cycling.Id);
            });
    }

    private static Task<(LiveTable, Func<PromptDto, bool>?)> AlicePlaysLand(string land, string[] battlefield)
    {
        var played = false;
        return Play(
            new Seat(Hand: [land], Battlefield: battlefield),
            new Seat(),
            t => _ =>
            {
                if (played || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
                played = true;
                return new PlayLandCommand(t.Alice.Zones.Hand.GetCards().First(c => c.Name == land).InstanceId);
            });
    }

    /// <summary>Alice activates <paramref name="permanent"/>'s first non-mana ability.</summary>
    private static Task<(LiveTable, Func<PromptDto, bool>?)> AliceActivates(string permanent, string[] battlefield)
    {
        var sent = false;
        return Play(
            new Seat(Battlefield: [.. battlefield, .. AliceLands]),
            new Seat(),
            t => p =>
            {
                if (sent || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
                var id = t.In(t.Alice, ZoneType.Battlefield, permanent).InstanceId;
                if (p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == id) is not { } ability) return null;
                sent = true;
                return new ActivateAbilityCommand(id, ability.AbilityId);
            });
    }
}
