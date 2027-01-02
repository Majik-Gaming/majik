using Majik.Core.Effects;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// majik.project#124 — the family of printed lines that are wholly a list of
/// the evergreen combat keywords (flying, reach, vigilance, haste, lifelink,
/// trample, deathtouch, first strike, double strike, menace, defender; CR 702)
/// on a creature card or a crewable Vehicle. Every card with a definition that
/// prints such a line is played in a real game once for each keyword of the
/// line, and the keyword is seen to act on that card: what it can block and be blocked by,
/// whether attacking taps it, when it attacks, when and where its combat
/// damage lands. The mechanism of each keyword is proved once by its
/// <c>[ProvesKeywordMechanism]</c> test (<c>KeywordEnforcement.Combat</c>);
/// together they are the <c>family:combat-keyword(…)</c> proof of the card's
/// done record.
/// <para>The reader takes whole lines only (reminder text is not rules text,
/// CR 207.2): "Flying, vigilance" is the family's, "Flying, protection from
/// black" and "Flying; this creature can block only creatures with flying."
/// are not.</para>
/// <para>A Vehicle is crewed first, by its own crew ability (CR 301.7a,
/// 702.122a; <see cref="CrewLinesInAGameTests"/> proves that line): nothing
/// else in these games makes it a creature. A keyword on any other card that
/// is not a creature is not read.</para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(CombatKeywordFamily))]
[PlaysFamily("combat-keyword")]
public sealed partial class CombatKeywordLinesInAGameTests
{
    // Another line of the card may give the other creatures haste, fixtures that are no card of the pool do not.
    private static bool SpreadsHaste(string name) => Majik.Core.CardData.EmbeddedCardRepository.Shared.GetByName(name)
        ?.OracleText?.Contains("Other creatures you control have haste.", StringComparison.Ordinal) == true;

    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Arcbound Stinger"] = "#4964 placed, it has no toughness: it enters with its counters only when cast",
        ["Archon of Cruelty"] = "#4964 another line of the card asks for targets",
        ["Bristlebud Farmer"] = "#4964 another line of the card asks a yes/no",
        ["Cabal Therapist"] = "#4964 another line of the card asks a yes/no",
        ["Earthshaker Khenra"] = "#4964 another line of the card asks for targets",
        ["Falkenrath Noble"] = "#4964 another line of the card asks for targets",
        ["Fear of Falling"] = "#4964 another line of the card asks for targets",
        ["Felothar, Dawn of the Abzan"] = "#4964 another line of the card asks a yes/no",
        ["Goldvein Hydra"] = "#4964 placed, it has no toughness: it enters with its counters only when cast",
        ["Hydroid Krasis"] = "#4964 placed, it has no toughness: it enters with its counters only when cast",
        ["Lumra, Bellow of the Woods"] = "#4964 its power and toughness count its controller's lands, and the games give it none",
        ["Marshal of the Lost"] = "#4964 another line of the card asks for targets (its attack trigger, since #3953)",
        ["Mossborn Hydra"] = "#4964 placed, it has no toughness: it enters with its counter only when cast",
        ["Primeval Titan"] = "#4964 another line of the card asks a yes/no",
        ["Reveillark"] = "#4964 another line of the card asks for targets",
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("combat-keyword");

    private static readonly Regex Reminder = new(@"\s*\([^()]*\)", RegexOptions.CultureInvariant);

    public static IEnumerable<((string Card, int Line), string Citation)> Claims() => Family.Claims();

    public static TheoryData<string> Cards() => Family.Cards();

    [SlicedTheory(CardRows = true)]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    // A declaration the rules refuse is a scripted seat's fault to the engine,
    // and here it is the subject: each game below names the faults it expects
    // and fails on any other.
    [ExpectsContainedFault]
    public Task EveryCombatKeywordLine_ActsOnItsCreatureInCombat(string name) => PlaysCard(name, Variant.Plain);

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlaysCard(name, Variant.Plain), containedFaults: true);

    /// <summary>The family's games of one card, under a generated scenario.</summary>
    internal static async Task PlaysCard(string name, Variant variant)
    {
        var keywords = Family.LinesOf(name).SelectMany(l => l.Parameters.Split(';')).Distinct().ToList();
        keywords.Should().NotBeEmpty();
        foreach (var keyword in keywords) await Plays(name, keyword, variant);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (row is { Faces.Count: 0, Toughness: "0" } && PrintedLines.Of(row).Count(line => line.Number > 0) == 1)
        {
            using var game = NewGame(variant);
            var entrant = await game.EnterAsync(You(game), name);
            game.CheckStateBasedActions();
            entrant.Zone.Should().Be(ZoneType.Graveyard, "zero toughness is checked before priority (CR 704.5f)");
        }
    }

    /// <summary>The family's games of one keyword on one creature card. A
    /// card whose keyword line the family does not read whole (a keyword of
    /// another kind stands beside them: "Flying, first strike, protection
    /// from black") plays them from its own <c>[Validates]</c> test, which is
    /// marked <c>[ExpectsContainedFault]</c> like the theory above.</summary>
    internal static Task Plays(string name, string keyword, Variant v = Variant.Plain) =>
        Plays(new CombatSubject(name, v, k => Prints(name, k), CanBlock(name)), keyword);

    internal static Task Plays(CombatSubject subject, string keyword) => keyword switch
    {
        "flying" => Flying(subject),
        "reach" => Reach(subject),
        "vigilance" => Vigilance(subject),
        "haste" => Haste(subject),
        "lifelink" => Lifelink(subject),
        "trample" => Trample(subject),
        "deathtouch" => Deathtouch(subject),
        "first strike" => FirstStrike(subject),
        "double strike" => DoubleStrike(subject),
        "menace" => Menace(subject),
        "defender" => Defender(subject),
        "indestructible" => Indestructible(subject),
        "hexproof" => Hexproof(subject),
        "battle cry" => BattleCry(subject),
        "shadow" or "horsemanship" or "skulk" => Evasion(subject, keyword),
        "flanking" => Flanking(subject),
        _ => throw new InvalidOperationException(keyword),
    };

    /// <summary>The expected card's text sets the combat frame, and the definition supplies the actual permanent.
    /// By-name games check each result immediately; the reading proof saves the same checks for its Check phase.</summary>
    internal sealed record CombatSubject(string Name, Variant Variant, Func<string, bool> Prints, bool CanBlock,
        CardDefinition? Definition = null, List<Action>? Checks = null, bool RemovedFlying = false, int Level = 0)
    {
        /// <summary>The name the game shows for the permanent: an adventurer card's front (CR 716.4, 721.4).</summary>
        public string Shown => Definition is null ? FaceCast.Front(EmbeddedCardRepository.Shared.GetByName(Name)!).Name : Name;

        public Permanent Put(TestGame game, bool testingDefender = false)
        {
            if (Definition is null)
            {
                var placed = Subject(game, Name);
                if (Level > 0) placed.Counters.Add(CounterType.Level, Level);
                // CR 704.5f. A creature whose size counts permanents starts with one of them when it would have no toughness.
                if (placed.GetEffectiveToughness() <= 0 && CountedSizeGame.Fodder(Name) is { } fodder)
                    game.Place(You(game), fodder.Card, fodder.Zone);
                // The separate restriction proof tests both sides of "unless". Here the card must
                // be allowed to enter combat so its printed keyword can make the difference.
                if (NamedCardFactory.DeclaredDefinitionOf(Name) is { } definition)
                    foreach (var rule in definition.Faces[0].Abilities.OfType<RuleEffects.StaticCombatRule>())
                    {
                        if (rule.Affects is SourceSelector { Filter: ObjectFilter.Not(ObjectFilter.GraveyardQuantity count) })
                            GraveyardCountArrangement.Enable(game, placed.Controller!, count.Condition);
                        if (rule.Affects is SourceSelector { Filter: ObjectFilter.Not(ObjectFilter.WithCounters { Kind: { } kind, AtLeast: var minimum }) }
                            && placed.Counters.Count(kind) < minimum)
                            placed.Counters.Add(kind, minimum - placed.Counters.Count(kind));
                        if (rule.Affects is SourceSelector { Filter: ObjectFilter.Not(ObjectFilter.PowerCompared { AtLeast: true } power) }
                            && placed.GetEffectivePower() < power.Value)
                            placed.Counters.Add(CounterType.PlusOnePlusOne, power.Value - placed.GetEffectivePower());
                    }
                var text = FaceCast.Front(EmbeddedCardRepository.Shared.GetByName(Name)!).Text;
                if (text.Contains("can't attack unless you control two or more other Wolves", StringComparison.Ordinal))
                    for (var i = 0; i < 2; i++)
                        game.Place(placed.Controller!, new Creature("Wolf", "{2}", 2, 2, subtypes: [CardSubtype.Wolf]));
                if (text.Contains("can't attack or block unless you control at least three other creatures", StringComparison.Ordinal))
                    for (var i = 0; i < 3; i++) game.Place(placed.Controller!, "Grizzly Bears");
                if (text.Contains("can't attack unless defending player has seven or more cards in their graveyard", StringComparison.Ordinal))
                    foreach (var opponent in game.Players.Where(player => player != placed.Controller))
                        while (opponent.Zones.Graveyard.Count < 7) game.Place(opponent, "Forest", ZoneType.Graveyard);
                if (text.Contains("can't block unless you have four or more cards in hand", StringComparison.Ordinal))
                    ConditionArrangement.SetHand(game, placed.Controller!, 4);
                if (!testingDefender && text.Contains("has a counter on it, it can attack as though it didn't have defender", StringComparison.Ordinal))
                    placed.Counters.Add(CounterType.Charge, 1);
                EnableMaxSpeedCombat(placed);
                AnswerOtherLines(game, placed);
                Crew(game, placed);
                return placed;
            }
            var card = Build(game, ZoneType.Battlefield);
            card.ClearSummoningSickness();
            if (!testingDefender) AllowAttackPastOtherRestrictions(card);
            return card;
        }

        // A card whose other line targets as these games go (CR 603.3d): none when it may be none, else the
        // subject itself; a line that wants another creature takes one that could already attack, so a creature
        // that arrived this turn is not given haste.
        internal static void AnswerOtherLines(TestGame game, Permanent subject, bool provePrintedHaste = false)
        {
            OtherLines.SilenceOwnEvents(game);
            game.Services.Triggers.AddAbilitySuppression(subject, ability => ability is TriggeredAbility trigger
                && trigger.Source == subject
                && trigger.Definition is { When: TriggerDef.ObjectAttacks, Effect: EffectDef.DoesNotUntapNextStep { TapFirst: true } });
            if (subject.Definition?.Faces[0].Abilities.OfType<TriggeredAbilityDef>().Any(frame =>
                    frame.Effect is EffectDef.KeywordAction { Action: KeywordActionKind.Venture or KeywordActionKind.TakeInitiative }) == true)
                DungeonGameBoard.Arrange(game);

            foreach (var seat in game.Players)
            {
                var script = game.Script(seat);
                script.OtherOptionalAnswer = () => false;
                // CR 118.12: a cost another line offers is declined too, after any answer the game already gives.
                var other = script.OtherDeclarativeYesNoAnswer;
                script.OtherDeclarativeYesNoAnswer = prompt => other?.Invoke(prompt) ?? false;
            }

            // A control trigger may give its target haste (CR 702.10b). Give it another target so the subject can
            // attack only because of its own printed haste.
            var otherCreature = provePrintedHaste && subject.Definition?.Faces[0].Abilities.OfType<TriggeredAbilityDef>()
                .Any(frame => frame.Effect.DescribeBorrowedTarget() is not null) == true
                ? game.Place(You(game), "Memnite") : null;
            foreach (var player in game.Players)
                game.Script(player).OtherTargets = request =>
                    request.MinTargets == 0 ? []
                    : otherCreature is not null && request.LegalCandidates.Contains(otherCreature) ? [otherCreature]
                    : request.LegalCandidates.Contains(subject) ? [subject]
                    : request.LegalCandidates.OrderBy(c => c is Permanent { HasSummoningSickness: true })
                        .ThenBy(c => c is Permanent { Controller: { } controller } && Table.Of(game).Bystanders.Contains(controller))
                        .Take(request.MinTargets).ToList();
        }

        // A creature yours since before this turn, for a line that gives "another target creature you control" haste.
        internal static void SpareForAnother(TestGame game, Player you, string name)
        {
            var text = EmbeddedCardRepository.Shared.GetByName(name) is { } row ? FaceCast.Front(row).Text : "";
            if (text.Contains("another target creature you control", StringComparison.Ordinal))
                ((Permanent)game.Place(you, "Memnite")).ClearSummoningSickness();
        }

        public Permanent Build(TestGame game, ZoneType zone) =>
            game.Place(You(game), (Permanent)DefinitionBuild.Build(Definition!, You(game)), zone);

        // CR 508.1a — allow attacks in the games of other keywords while leaving defender on the creature.
        public void AllowAttackPastOtherRestrictions(Permanent card)
        {
            if (Prints("defender")) card.ActiveEffects!.Register(RuleEffects.AttacksAsThoughNoDefenderThisTurn(card));
            EnableMaxSpeedCombat(card);
        }

        private static void EnableMaxSpeedCombat(Permanent card)
        {
            if (NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Abilities
                .OfType<RuleEffects.StaticCombatRule>().Any(rule =>
                    rule.Affects is SourceSelector { Filter: ObjectFilter.Not(ObjectFilter.YouAreAtMaxSpeed) }) == true)
                SpeedRules.Change(card.Controller!, 4);
        }

        // Use the supplied definition here so a real rules regression cannot turn an
        // unexpected refusal into an expected one by changing the host's live abilities.
        public bool Defines(string keyword) => Definition is null ? Prints(keyword)
            : Definition.Faces[0].Abilities.OfType<AbilityDef.Keyword>()
                .Any(ability => ability.Name.Equals(keyword, StringComparison.OrdinalIgnoreCase));

        public bool BlocksFlyers => Defines("flying") || Defines("reach");

        public void AcknowledgeBlockAgainstAddedFlying(Fought fought, Player defender, string groundBlocker)
        {
            if (!Prints("flying") && Defines("flying"))
                fought.AcknowledgeFlyingRefusal(defender, groundBlocker, Shown);
        }

        public void Check(TestGame game, Action check)
        {
            if (Checks is null)
            {
                check();
                return;
            }
            Checks.Add(() =>
            {
                using var scope = game.Game.EnterScope();
                check();
            });
        }
    }

    // ── the keywords ────────────────────────────────────────────────────

    /// <summary>CR 702.9b on a card with protection from colors: the blockers have no color, so only flying decides.</summary>
    internal static async Task FliesPastColorless(string name, string ground = "Memnite", string flier = "Ornithopter")
    {
        foreach (var blockerName in new[] { ground, flier })
        {
            // The refused block is a contained fault: the only one.
            using var refusals = EngineDiagnostics.Collect();
            using var g = NewGame(Variant.Plain);
            OtherLines.SilenceOwnEvents(g);
            var card = Subject(g, name);
            var blocker = Other(g, Foe(g), blockerName);
            var fought = await Fight(g, You(g), WithAttackCompany(g, card), (blocker, card));
            fought.Attacked(card).Should().BeTrue($"{name} attacks");
            refusals.Faults.Should().HaveCount(blockerName == ground ? 1 : 0);
            if (blockerName == ground)
            {
                fought.AcknowledgeFlyingRefusal(Foe(g), blockerName, card.Name);
                fought.Blocks.Should().BeEmpty($"{name} has flying (CR 702.9b)");
                fought.Refused.Should().ContainSingle().Which.Should().Contain("flying");
            }
            else
            {
                fought.Blocked(blocker, card).Should().BeTrue($"a creature with flying blocks {name} (CR 702.9b)");
                fought.Refused.Should().BeEmpty();
            }
        }
    }

    /// <summary>CR 702.9b — it is blocked only by flying or reach; 702.9c — it
    /// blocks a creature with flying. By-name games of a card with defender
    /// play its block; the reading proof can give the host permission to attack.</summary>
    private static async Task Flying(CombatSubject subject)
    {
        var name = subject.Shown;
        // A creature that can attack only on an empty board proves flying by blocking a flier instead.
        var printed = EmbeddedCardRepository.Shared.GetByName(subject.Name)?.OracleText;
        var needsEmptyBoard = printed?.Contains("can't attack if there's another creature on the battlefield.", StringComparison.Ordinal) == true;
        if (subject.Definition is not null || !subject.Prints("defender") && !needsEmptyBoard)
        {
            using (var g = NewGame(subject.Variant))
            {
                var card = subject.Put(g);
                var bears = Other(g, Foe(g), "Grizzly Bears");
                // Pair the attempted blocker with a legal one so menace cannot hide a missing flying restriction.
                (Permanent Blocker, Permanent Attacker)[] blocks = subject.Definition is not null && subject.Prints("menace")
                    ? [(bears, card), (Other(g, Foe(g), "Giant Spider"), card)]
                    : [(bears, card)];
                var fought = await Fight(g, You(g), WithAttackCompany(g, card), blocks);
                if (subject.Defines("flying"))
                    fought.AcknowledgeFlyingRefusal(Foe(g), bears.Name, name);
                subject.Check(g, () =>
                {
                    fought.Attacked(card).Should().BeTrue($"{name} attacks");
                    fought.Blocks.Should().BeEmpty($"{name} has flying: Grizzly Bears, with neither flying nor reach, cannot block it (CR 702.9b)");
                    fought.Refused.Should().ContainSingle().Which.Should().Contain($"{Foe(g).Name} answered a decision").And.Contain("DeclareBlockers");
                    if (!subject.Prints("menace")) fought.Refused[0].Should().Contain($"Grizzly Bears can't block {name}").And.Contain("flying");
                    bears.Zone.Should().Be(ZoneType.Battlefield);
                });
            }

            using (var g = NewGame(subject.Variant))
            {
                var card = subject.Put(g);
                // The legal flying blocker must also satisfy the attacker's printed color restriction (CR 509.1b).
                var forbidsBlue = printed?.Contains("can't be blocked by blue creatures", StringComparison.Ordinal) == true;
                var flier = Other(g, Foe(g), forbidsBlue ? "Suntail Hawk" : "Storm Crow");
                var spider = Other(g, Foe(g), "Giant Spider");
                var fought = await Fight(g, You(g), WithAttackCompany(g, card), (flier, card), (spider, card));
                subject.Check(g, () =>
                {
                    fought.Blocked(flier, card).Should().BeTrue($"a creature with flying blocks {name} (CR 702.9b)");
                    fought.Blocked(spider, card).Should().BeTrue($"a creature with reach blocks {name} (CR 702.9b, 702.17b)");
                    fought.Refused.Should().BeEmpty();
                });
            }
        }

        // A card that neither attacks nor blocks small creatures shows its flying on a larger flier.
        var onlyLarge = !subject.CanBlock && subject.Definition is null && subject.Prints("defender");
        if (subject.CanBlock || onlyLarge)
        {
            using var g = NewGame(subject.Variant);
            var card = subject.Put(g);
            var crow = Other(g, Foe(g), onlyLarge ? "Serra Angel" : "Storm Crow");
            // CR 506.5 — a restricted flier needs a second legal blocker for the flying test.
            (Permanent Blocker, Permanent Attacker)[] blocks =
                CombatDeclarationRules.HasMarker(card, CombatDeclarationRules.CantBlockAloneKeyword)
                    ? [(card, crow), (Other(g, You(g), "Giant Spider"), crow)]
                    : [(card, crow)];
            // CR 508.1b: a player-only shield still lets their planeswalker be attacked and defended.
            var target = g.Services.Effects.ForbiddenAttack(crow, You(g)) is not null
                ? Other(g, You(g), "Jace Beleren") : null;
            PayAnyAttackTax(g, Foe(g), crow);
            var fought = await FightAt(g, Foe(g), [crow], target, castDamageToEachOpponent: 0, blocks);
            if (subject.RemovedFlying || !subject.BlocksFlyers)
                fought.AcknowledgeFlyingRefusal(You(g), name, crow.Name);
            subject.Check(g, () =>
            {
                fought.Blocked(card, crow).Should().BeTrue($"{name} has flying: it blocks a creature with flying (CR 702.9b)");
                fought.Refused.Should().BeEmpty();
            });
        }
    }

    // CR 506.5 — keep the other printed restriction in force while testing flying. An ability that makes the defending
    // player sacrifice when the creature attacks alone would take the blocker.
    private static Permanent[] WithAttackCompany(TestGame game, Permanent card)
    {
        if (card.Name == GadrakInAGameTests.Gadrak)
        {
            for (var artifact = 0; artifact < 4; artifact++)
                Other(game, You(game), "Darksteel Relic");
        }

        return CombatDeclarationRules.HasMarker(card, CombatDeclarationRules.CantAttackAloneKeyword)
            || card.Abilities.OfType<TriggeredAbility>().Any(ability => ability.Definition is
                { When: TriggerDef.AttacksAlone, Effect: EffectDef.PlayerSacrifices })
            ? [card, Other(game, You(game), "Grizzly Bears")]
            : [card];
    }

    // CR 508.1g — a subject that taxes attacks (Windborn Muse) is paid, so the crow attacks and can be blocked.
    private static void PayAnyAttackTax(TestGame game, Player attacker, Permanent creature)
    {
        var tax = game.Game.Services.AttackRestrictions.CostToAttack([new AttackerDeclaration(creature, You(game))]);
        if (tax == 0) return;
        for (var i = 0; i < tax; i++) Other(game, attacker, "Wastes");
        game.Script(attacker).QueueYesNo(true);
    }

    /// <summary>CR 702.17b — it blocks a creature with flying.</summary>
    private static async Task Reach(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        var card = subject.Put(g);
        var crow = Other(g, Foe(g), "Storm Crow");
        var bears = Other(g, You(g), "Grizzly Bears");
        var fought = await Fight(g, Foe(g), [crow], (card, crow), (bears, crow));
        fought.AcknowledgeFlyingRefusal(You(g), subject.BlocksFlyers ? bears.Name : name, crow.Name);
        subject.Check(g, () =>
        {
            fought.Blocked(card, crow).Should().BeTrue($"{name} has reach: it blocks a creature with flying (CR 702.17b)");
            fought.Blocked(bears, crow).Should().BeFalse("Grizzly Bears beside it has neither flying nor reach (CR 702.9b)");
            fought.Refused.Should().ContainSingle().Which.Should()
                .Contain($"{You(g).Name} answered a decision").And.Contain("DeclareBlockers").And.Contain("Grizzly Bears can't block Storm Crow");
        });

        if (subject.Definition is not null && !subject.Prints("flying"))
            await ReachCanBeBlockedFromTheGround(subject);
    }

    private static async Task ReachCanBeBlockedFromTheGround(CombatSubject subject)
    {
        using var g = NewGame(subject.Variant);
        var card = subject.Put(g);
        var bears = Other(g, Foe(g), "Grizzly Bears");
        (Permanent Blocker, Permanent Attacker)[] blocks = subject.Prints("menace")
            ? [(bears, card), (Other(g, Foe(g), "Giant Spider"), card)]
            : [(bears, card)];
        var fought = await Fight(g, You(g), [card], blocks);
        subject.AcknowledgeBlockAgainstAddedFlying(fought, Foe(g), bears.Name);
        subject.Check(g, () =>
        {
            fought.Blocked(bears, card).Should().BeTrue("reach allows blocking a flyer but does not give flying (CR 702.9b, 702.17b)");
            fought.Refused.Should().BeEmpty();
        });
    }

    /// <summary>CR 702.20b — attacking does not tap it.</summary>
    private static async Task Vigilance(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        var card = subject.Put(g);
        var bears = Other(g, You(g), "Grizzly Bears");
        // CR 611.3a, 508.1f. A sibling line may give the companion vigilance before the attack.
        var companionHasVigilance = bears.HasEffectiveKeyword("Vigilance");
        var tapped = g.Record<PermanentTappedEvent>();
        var fought = await Fight(g, You(g), [card, bears]);
        subject.Check(g, () =>
        {
            fought.Attacked(card).Should().BeTrue($"{name} attacks");
            tapped.Should().NotContain(t => ReferenceEquals(t.Permanent, card), $"{name} has vigilance: attacking does not tap it (CR 702.20b)");
            card.IsTapped.Should().BeFalse();
            tapped.Any(t => ReferenceEquals(t.Permanent, bears)).Should().Be(!companionHasVigilance,
                "Grizzly Bears attacked beside it and was tapped unless the card gives it vigilance (CR 508.1f, 702.20b)");
            fought.Refused.Should().BeEmpty();
        });
        if (companionHasVigilance)
        {
            using var withoutGrant = NewGame(subject.Variant);
            var companion = Other(withoutGrant, You(withoutGrant), "Grizzly Bears");
            var normalCombat = await Fight(withoutGrant, You(withoutGrant), [companion]);
            normalCombat.Attacked(companion).Should().BeTrue();
            companion.IsTapped.Should().BeTrue("without the grant, the same creature taps to attack");
        }
    }

    /// <summary>CR 702.10b — it attacks the turn it came under its controller's control.</summary>
    private static async Task Haste(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        var you = You(g);
        // Taken or copied this turn, it came under your control this turn as a cast creature does (CR 302.6).
        if (subject.Variant is Variant.ControlChange or Variant.Copy)
        {
            var table = Table.Of(g);
            var staged = table.Stage(subject.Name);
            SupplySetupCounter(staged);
            CombatSubject.AnswerOtherLines(g, staged, provePrintedHaste: true);
            CombatSubject.SpareForAnother(g, you, subject.Name);
            var stagedBears = table.Stage("Grizzly Bears");
            var mine = new List<Permanent>();
            // In this turn's main phase: one that came earlier has been yours since the turn began.
            g.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                var gained = table.TakeNow(staged);
                SupplySetupCounter(gained); // A permanent copy does not copy the counters.
                mine.Add(gained);
                subject.AllowAttackPastOtherRestrictions(gained);
                mine.Add(table.TakeNow(stagedBears));
                g.Script(you).QueueAttackers(new CombatPlan(
                    [new AttackerDeclaration(mine[1], Foe(g)), new AttackerDeclaration(mine[0], Foe(g))]));
                return CrewActivation(g, mine[0]) is { } crew ? crew() : PriorityAction.Pass;
            });
            var combat = await Fight(g, you, []);
            if (!SpreadsHaste(subject.Name)) combat.AcknowledgeRefusal<DeclareAttackers>(you, "Grizzly Bears can't attack (CR 508.1a).");
            subject.Check(g, () =>
            {
                mine.Should().HaveCount(2, "both came under your control this turn");
                combat.Attacked(mine[0]).Should().BeTrue($"{name} has haste: it attacks the turn it arrived (CR 702.10b, 302.6)");
                combat.Attacked(mine[1]).Should().Be(SpreadsHaste(subject.Name), "only a haste the card gives lets the Bears attack (CR 302.6)");
                if (SpreadsHaste(subject.Name)) combat.Refused.Should().BeEmpty();
                else combat.Refused.Should().ContainSingle().Which.Should()
                    .Contain($"{you.Name} answered a decision").And.Contain("DeclareAttackers").And.Contain("Grizzly Bears can't attack");
            });
            return;
        }

        var row = subject.Definition is null ? EmbeddedCardRepository.Shared.GetByName(subject.Name)! : null;
        var card = row is null ? subject.Build(g, ZoneType.Hand) : (Permanent)g.Place(you, subject.Name, ZoneType.Hand);
        // Held outside the hand until it is cast, out of the way of a subject
        // that has its controller discard as it enters.
        var bears = (Permanent)g.Place(you, "Grizzly Bears", ZoneType.Exile);
        var price = row is null ? null : FaceCast.Front(row).ManaCost;
        if (card.ManaCostValue is { HasX: true } variable)
        {
            g.Script(you).QueueX(1);
            price = variable.WithX(1).ToBraceString();
        }
        foreach (var land in LandsFor(price).Concat(["Forest", "Wastes"])) g.Place(you, land);
        Table.Sustain(g, subject.Name, you);
        // Decline each optional entry counter before testing the creature's printed haste.
        foreach (var marker in card.Abilities.OfType<KeywordAbility>().Where(UnleashReplacement.IsMarker))
            g.Script(you).QueueYesNo(false);
        if (row is not null) OtherLines.Answer(g, row, you, Foe(g));
        CombatSubject.AnswerOtherLines(g, card, provePrintedHaste: true);
        CombatSubject.SpareForAnother(g, you, subject.Name);
        var arrived = g.Record<Majik.Core.Events.CardMovedEvent>();
        g.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.CastSpell(card, []));
        // CR 307.1 — a creature is cast with the stack empty: pass until the
        // first spell, and what it triggers, has resolved. A Vehicle is crewed
        // once both have arrived.
        var crewAsked = false;
        for (var i = 0; i < 8; i++)
        {
            g.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, ctx =>
            {
                if (ctx.Stack.Count > 0) return PriorityAction.Pass;
                if (bears.Zone == ZoneType.Exile)
                {
                    subject.AllowAttackPastOtherRestrictions(card);
                    g.Place(you, bears, ZoneType.Hand);
                    return new PriorityAction.CastSpell(bears, []);
                }

                if (crewAsked || card.Zone != ZoneType.Battlefield) return PriorityAction.Pass;
                crewAsked = true;
                return CrewActivation(g, card) is { } crew ? crew() : PriorityAction.Pass;
            });
        }
        // Check the deliberate illegal attacker first, even when the reading under mutation also loses haste.
        var fought = await Fight(g, you, [bears, card], OrdinalCastGame.DamageToEachOpponentOnTheSecondCast(row));
        if (!SpreadsHaste(subject.Name)) fought.AcknowledgeRefusal<DeclareAttackers>(you, "Grizzly Bears can't attack (CR 508.1a).");
        subject.Check(g, () =>
        {
            arrived.Should().Contain(m => ReferenceEquals(m.Card, card) && m.ToZone == ZoneType.Battlefield, $"{name} was cast this turn");
            bears.Zone.Should().Be(ZoneType.Battlefield, "Grizzly Bears was cast this turn");
            fought.Attacked(card).Should().BeTrue($"{name} has haste: it attacks the turn it arrived (CR 702.10b, 302.6)");
            fought.Attacked(bears).Should().Be(SpreadsHaste(subject.Name), "only a haste the card gives lets the Bears attack (CR 302.6)");
            if (SpreadsHaste(subject.Name)) fought.Refused.Should().BeEmpty();
            else fought.Refused.Should().ContainSingle().Which.Should()
                .Contain($"{you.Name} answered a decision").And.Contain("DeclareAttackers").And.Contain("Grizzly Bears can't attack");
        });
    }

    /// <summary>CR 702.15b — its damage also has its controller gain that much life.</summary>
    private static async Task Lifelink(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        var card = subject.Put(g);
        Strengthen(g, card, atLeast: 1);
        var gained = g.Record<Majik.Core.Events.LifeChangedEvent>();
        var fought = await Fight(g, You(g), [card]);
        subject.Check(g, () =>
        {
            var dealt = fought.DealtBy(card, Foe(g));
            dealt.Should().BePositive($"{name} attacks unblocked and deals combat damage");
            var expected = fought.Damage.Where(hit => ReferenceEquals(hit.Source, card) && ReferenceEquals(hit.TargetPlayer, Foe(g)))
                .Sum(hit => You(g).PreviewLifeGain(hit.Amount));
            You(g).LifeTotal.Should().Be(20 + expected, $"{name} has lifelink: each hit causes one gain, subject to replacements (CR 702.15b, 614.6)");
            gained.Should().NotBeEmpty();
            fought.Refused.Should().BeEmpty();
        });
    }

    /// <summary>CR 702.19b — damage beyond lethal to its blockers goes to the player it attacks.</summary>
    private static async Task Trample(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        Table.Sustain(g, subject.Name, You(g));
        var card = subject.Put(g);
        var blockers = Small(g, subject);
        Strengthen(g, card, atLeast: blockers.Count + 1);
        var fought = await Fight(g, You(g), [card], blockers.Select(b => (b, card)).ToArray());
        subject.AcknowledgeBlockAgainstAddedFlying(fought, Foe(g), blockers[0].Name);
        subject.Check(g, () =>
        {
            foreach (var blocker in blockers)
            {
                fought.Blocked(blocker, card).Should().BeTrue($"{blocker.Name} blocks {name}");
                fought.DealtBy(card, blocker).Should().Be(1, "lethal damage to a 1/1 that blocks it is 1 (CR 702.19b, 510.1c)");
                blocker.Zone.Should().Be(ZoneType.Graveyard);
            }
            var onPlayer = fought.DealtBy(card, Foe(g));
            onPlayer.Should().BePositive($"{name} has trample: the rest of its damage is dealt to the player it attacks (CR 702.19b)");
            fought.Refused.Should().BeEmpty();
        });
    }

    /// <summary>CR 702.2b, 704.5h — any damage it deals to a creature destroys it.</summary>
    private static async Task Deathtouch(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        g.Services.Triggers.AddAbilitySuppression(g, ability => ability is TriggeredAbility
            { Definition.When: TriggerDef.AttacksAlone });
        var card = subject.Put(g);
        Strengthen(g, card, atLeast: 1);
        var power = card.GetEffectivePower() < 1 ? card.GetEffectivePower() + 3 : card.GetEffectivePower();
        // A creature that "can't be blocked by creatures with power 2 or less" (CR 509.1b) is blocked by one with more power.
        var wallName = subject.Prints("flying") ? "Hover Barrier"
            : EmbeddedCardRepository.Shared.GetByName(subject.Name)?.OracleText?.Contains("can't be blocked by creatures with power", StringComparison.Ordinal) == true
                ? "Redwood Treefolk" : "Wall of Stone";
        var toughness = int.Parse(EmbeddedCardRepository.Shared.GetByName(wallName)!.Toughness!, System.Globalization.CultureInfo.InvariantCulture);
        // One Wall when its toughness is more than the damage; else two, with 1 damage for the first.
        var walls = Enumerable.Range(0, subject.Prints("menace") || power >= toughness ? 2 : 1).Select(_ => Other(g, Foe(g), wallName)).ToList();
        if (walls.Count == 2 && power >= 2) g.Script(You(g)).QueueCombatDamage(1, power - 1);
        var fought = await Fight(g, You(g), [card], walls.Select(w => (w, card)).ToArray());
        subject.AcknowledgeBlockAgainstAddedFlying(fought, Foe(g), wallName);
        subject.Check(g, () =>
        {
            var dealt = fought.DealtBy(card, walls[0]);
            dealt.Should().BeInRange(1, toughness - 1, $"{name} deals the {wallName} (toughness {toughness}) less damage than its toughness");
            walls[0].Zone.Should().Be(ZoneType.Graveyard, $"{name} has deathtouch: a creature it dealt any damage to is destroyed (CR 702.2b, 704.5h)");
            fought.Refused.Should().BeEmpty();
        });
    }

    /// <summary>CR 702.7b, 510.4 — it deals its combat damage before creatures without first strike.</summary>
    private static async Task FirstStrike(CombatSubject subject)
    {
        if (subject.Definition is null && subject.Prints("defender"))
        {
            await FirstStrikeAsBlocker(subject);
            return;
        }

        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        var card = subject.Put(g);
        var blockers = Small(g, subject);
        Strengthen(g, card, atLeast: blockers.Count);
        var fought = await Fight(g, You(g), [card], blockers.Select(b => (b, card)).ToArray());
        subject.AcknowledgeBlockAgainstAddedFlying(fought, Foe(g), blockers[0].Name);
        subject.Check(g, () =>
        {
            foreach (var blocker in blockers)
            {
                fought.Blocked(blocker, card).Should().BeTrue($"{blocker.Name} blocks {name}");
                fought.DealtBy(card, blocker).Should().BePositive();
                blocker.Zone.Should().Be(ZoneType.Graveyard);
                fought.Damage.Should().NotContain(d => ReferenceEquals(d.Source, blocker),
                    $"{name} has first strike: the 1/1 that blocked it died before the step in which it would have dealt its damage (CR 702.7b, 510.4)");
            }
            fought.Refused.Should().BeEmpty();
        });
    }

    private static async Task FirstStrikeAsBlocker(CombatSubject subject)
    {
        using var game = NewGame(subject.Variant);
        var blocker = subject.Put(game);
        var attacker = Other(game, Foe(game), "Memnite");
        Strengthen(game, blocker, atLeast: 1);
        var fought = await Fight(game, Foe(game), [attacker], (blocker, attacker));

        fought.Blocked(blocker, attacker).Should().BeTrue();
        fought.DealtBy(blocker, attacker).Should().BePositive();
        blocker.IsPresentOnBattlefield.Should().BeTrue();
        attacker.Zone.Should().Be(ZoneType.Graveyard);
        fought.Damage.Should().NotContain(hit => ReferenceEquals(hit.Source, attacker),
            $"{subject.Name} deals lethal first-strike damage before the attacker can reply (CR 702.7b, 510.4)");
        fought.Refused.Should().BeEmpty();
    }

    /// <summary>CR 702.4b — it deals combat damage in both combat damage steps.</summary>
    private static async Task DoubleStrike(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        var card = subject.Put(g);
        Strengthen(g, card, atLeast: 1);
        var powersAtDamage = new List<int>();
        g.Services.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (ReferenceEquals(hit.Source, card) && hit.TargetPlayer == Foe(g))
                powersAtDamage.Add(card.CombatDamagePower());
        });
        var fought = await Fight(g, You(g), [card]);
        subject.Check(g, () =>
        {
            var hits = fought.Damage.Where(d => ReferenceEquals(d.Source, card) && d.TargetPlayer == Foe(g)).ToList();
            hits.Should().HaveCount(2, $"{name} has double strike: it deals combat damage in both steps (CR 702.4b)");
            hits.Select(hit => hit.Amount).Should().Equal(powersAtDamage);
            fought.Refused.Should().BeEmpty();
        });
    }

    /// <summary>CR 702.111b — it is blocked only by two or more creatures.</summary>
    private static async Task Menace(CombatSubject subject)
    {
        var name = subject.Shown;
        var (first, second) = subject.Prints("flying") ? ("Storm Crow", "Giant Spider") : ("Grizzly Bears", "Hill Giant");
        using (var g = NewGame(subject.Variant))
        {
            var card = subject.Put(g);
            var one = Other(g, Foe(g), first);
            Other(g, Foe(g), second);
            var fought = await Fight(g, You(g), [card], (one, card));
            subject.AcknowledgeBlockAgainstAddedFlying(fought, Foe(g), one.Name);
            if (subject.Defines("menace"))
                fought.AcknowledgeRefusal<DeclareBlockers>(Foe(g),
                    $"{name} can't be blocked except by 2 or more creatures (CR 509.1b).");
            subject.Check(g, () =>
            {
                fought.Attacked(card).Should().BeTrue($"{name} attacks");
                fought.Blocks.Should().BeEmpty($"{name} has menace: one creature cannot block it (CR 702.111b)");
                fought.Refused.Should().ContainSingle().Which.Should()
                    .Contain($"{Foe(g).Name} answered a decision").And.Contain("DeclareBlockers").And.Contain("or more creatures");
            });
        }

        using (var g = NewGame(subject.Variant))
        {
            var card = subject.Put(g);
            var one = Other(g, Foe(g), first);
            var two = Other(g, Foe(g), second);
            var fought = await Fight(g, You(g), [card], (one, card), (two, card));
            subject.AcknowledgeBlockAgainstAddedFlying(fought, Foe(g), one.Name);
            subject.Check(g, () =>
            {
                fought.Blocked(one, card).Should().BeTrue($"two creatures block {name} (CR 702.111b)");
                fought.Blocked(two, card).Should().BeTrue();
                fought.Refused.Should().BeEmpty();
            });
        }
    }

    /// <summary>CR 702.3b — it cannot attack; it blocks.</summary>
    private static async Task Defender(CombatSubject subject)
    {
        var name = subject.Shown;
        using (var g = NewGame(subject.Variant))
        {
            var card = subject.Put(g, testingDefender: true);
            var bears = Other(g, You(g), "Grizzly Bears");
            var fought = await Fight(g, You(g), [card, bears]);
            if (subject.Defines("defender"))
                fought.AcknowledgeRefusal<DeclareAttackers>(You(g), $"{name} can't attack (CR 508.1a).");
            subject.Check(g, () =>
            {
                fought.Attacked(card).Should().BeFalse($"{name} has defender: it cannot attack (CR 702.3b)");
                fought.Attacked(bears).Should().BeTrue("Grizzly Bears beside it attacks");
                card.IsTapped.Should().BeFalse();
                fought.Refused.Should().ContainSingle().Which.Should()
                    .Contain($"{You(g).Name} answered a decision").And.Contain("DeclareAttackers").And.Contain($"{name} can't attack");
            });
        }

        if (subject.CanBlock)
        {
            using var g = NewGame(subject.Variant);
            var card = subject.Put(g, testingDefender: true);
            var bears = Other(g, Foe(g), "Grizzly Bears");
            var fought = await Fight(g, Foe(g), [bears], (card, bears));
            subject.Check(g, () =>
            {
                fought.Blocked(card, bears).Should().BeTrue($"{name} has defender: it still blocks (CR 702.3b)");
                fought.Refused.Should().BeEmpty();
            });
        }
    }

    /// <summary>CR 702.12b, 704.5f — damage, deathtouch damage and "destroy" leave it; 0 toughness does not.</summary>
    private static async Task Indestructible(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        var you = You(g);
        g.SetTurn(you, StepStateType.PreCombatMain, turn: 2);
        var card = subject.Put(g);
        var rats = Other(g, Foe(g), "Typhoid Rats");
        var bears = Other(g, Foe(g), "Grizzly Bears");

        await Cast(g, you, "Prey Upon", "G", card, rats);
        var afterDeathtouch = card.Zone;

        var toughness = card.GetEffectiveToughness();
        for (var dealt = card.MarkedDamage; dealt < toughness && card.Zone == ZoneType.Battlefield; dealt += 3)
            await Cast(g, you, "Lightning Bolt", "R", card);
        var (afterDamage, marked) = (card.Zone, card.MarkedDamage);

        await Cast(g, you, "Day of Judgment", "2WW");
        var (afterDestroy, bearsAfterDestroy) = (card.Zone, bears.Zone);

        if (card.Zone == ZoneType.Battlefield) g.Script(you).QueueX(card.GetEffectiveToughness());
        await Cast(g, you, "Toxic Deluge", "2B");
        var afterShrink = card.Zone;

        subject.Check(g, () =>
        {
            afterDeathtouch.Should().Be(ZoneType.Battlefield, $"{name} has indestructible: deathtouch damage does not destroy it (CR 704.5h, 702.12b)");
            marked.Should().BeGreaterThanOrEqualTo(toughness, $"{name} was dealt lethal damage");
            afterDamage.Should().Be(ZoneType.Battlefield, $"{name} has indestructible: lethal damage does not destroy it (CR 704.5g)");
            bearsAfterDestroy.Should().Be(ZoneType.Graveyard, "Day of Judgment destroyed the creatures");
            afterDestroy.Should().Be(ZoneType.Battlefield, $"{name} has indestructible: it cannot be destroyed (CR 702.12b)");
            afterShrink.Should().Be(ZoneType.Graveyard, $"{name} with 0 toughness is put into the graveyard, which is not destruction (CR 704.5f)");
        });
    }

    /// <summary>CR 702.11b — an opponent cannot target it, its controller can, and an effect on every creature reaches it.</summary>
    private static async Task Hexproof(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        var you = You(g);
        g.SetTurn(Foe(g), StepStateType.PreCombatMain, turn: 2);
        var card = subject.Put(g);

        bool theirs;
        using (var faults = EngineDiagnostics.Collect())
        {
            theirs = await Cast(g, Foe(g), "Lightning Bolt", "R", card);
            // The illegal choice is the subject here (CR 702.11b).
            foreach (var refusal in faults.Faults.Select(f => f.Exception).OfType<IllegalAnswerException>())
                FailOnUnexpectedContainedFaultAttribute.Acknowledge(refusal);
        }

        var yours = await Cast(g, you, "Giant Growth", "G", card);
        await Cast(g, Foe(g), "Day of Judgment", "2WW");
        var after = card.Zone;

        subject.Check(g, () =>
        {
            theirs.Should().BeFalse($"{name} has hexproof: an opponent cannot target it (CR 702.11b)");
            yours.Should().BeTrue($"its controller can target {name} (CR 702.11b)");
            after.Should().Be(subject.Prints("indestructible") ? ZoneType.Battlefield : ZoneType.Graveyard,
                "hexproof does not stop an effect that does not target (CR 702.11b, 115.10)");
        });
    }

    /// <summary>CR 702.91a — when it attacks, each other attacking creature gets +1/+0; a creature that stays home does not.</summary>
    private static async Task BattleCry(CombatSubject subject)
    {
        var name = subject.Shown;
        using var g = NewGame(subject.Variant);
        var card = subject.Put(g);
        var first = Other(g, You(g), "Grizzly Bears");
        var second = Other(g, You(g), "Grizzly Bears");
        var home = Other(g, You(g), "Grizzly Bears");
        var power = card.GetEffectivePower();
        var homePower = 0;
        AtDamage(g, () => homePower = home.GetEffectivePower());
        var fought = await Fight(g, You(g), [card, first, second]);
        subject.Check(g, () =>
        {
            fought.Attacked(card).Should().BeTrue($"{name} attacks");
            fought.DealtBy(first, Foe(g)).Should().Be(3, $"{name} has battle cry: each other attacking creature gets +1/+0 (CR 702.91a)");
            fought.DealtBy(second, Foe(g)).Should().Be(3);
            fought.DealtBy(card, Foe(g)).Should().Be(power, "battle cry does not pump its own source (CR 702.91a)");
            homePower.Should().Be(2, "a creature that is not attacking gets nothing (CR 702.91a)");
            fought.Refused.Should().BeEmpty();
        });
    }

    private static void AtDamage(TestGame g, Action read) =>
        g.Services.EventBus.Subscribe<CombatDamageDealtEvent>(_ => read());

    private static async Task<bool> Cast(TestGame g, Player player, string name, string mana, params object[] targets)
    {
        var spell = g.Place(player, name, ZoneType.Hand);
        g.AddMana(player, mana);
        var cast = await g.CastAsync(player, spell, targets);
        if (cast) await g.ResolveAsync();
        return cast;
    }

    // ── the game ────────────────────────────────────────────────────────

    private static readonly string[] Library = ["Wastes", "Wastes", "Wastes"];

    internal static TestGame NewGame(Variant v = Variant.Plain)
    {
        var game = Table.New(v, Library);
        OtherLines.DeclineUnscriptedFabricate(game);
        OtherLines.DeclineUnscriptedExert(game);
        if (v == Variant.ThreeSeats)
        {
            game.Place(game.Bob, "Mountain");
            game.Place(game.Bob, "Forest", ZoneType.Hand);
            game.Place(game.Bob, "Island", ZoneType.Graveyard);
        }
        return game;
    }

    private static Player You(TestGame g) => Table.Of(g).You;

    private static Player Foe(TestGame g) => Table.Of(g).Foe;

    /// <summary>The card on your battlefield since an earlier turn.</summary>
    internal static Permanent Subject(TestGame g, string name)
    {
        var table = Table.Of(g);
        // CR 704.5f: a creature with printed toughness zero needs a continuous boost before it is in combat.
        if (EmbeddedCardRepository.Shared.GetByName(name) is { Faces.Count: 0, Toughness: "0" })
            g.Place(table.You, "Glorious Anthem");
        ControlStateEventGame.SustainForOtherLines(g, name);
        var card = table.Put(name);
        // CR 704.5f: a creature whose size counts your artifacts needs some to stay (Broodstar).
        if (name == "Broodstar")
            for (var i = 0; i < 2; i++) g.Place(card.Controller!, "Mind Stone");
        // CR 704.5f: Soramaro is as large as its caster's hand.
        if (name == "Soramaro, First to Dream")
            for (var i = 0; i < 2; i++) g.Place(card.Controller!, "Wastes", ZoneType.Hand);
        if (FaceCast.Front(EmbeddedCardRepository.Shared.GetByName(name)!).Text
            .Contains("can't attack or block unless you control three or more creatures", StringComparison.Ordinal))
            for (var i = 0; i < 2; i++) g.Place(card.Controller!, "Grizzly Bears");
        SupplySetupCounter(card);
        LetAttack(g, name);
        return card;
    }

    // Represent a viable X creature, or a printed 0/0 that takes its body as it enters as a copy, already on the
    // battlefield in these keyword scenarios. The actual entry effect has its own games.
    private static void SupplySetupCounter(Permanent card)
    {
        var takesItsBodyOnEntry = card.ManaCostValue.HasX
            || (card as Card)?.Definition?.Faces[0].Abilities.OfType<Majik.Core.Definitions.EntersAsCopyDef>().Any() == true;
        if (takesItsBodyOnEntry && card.IsEffectivelyCreature() && card.GetEffectiveToughness() == 0)
            card.Counters.Add(CounterType.PlusOnePlusOne);
    }

    // CR 508.1c — a creature that may attack only in some states is put into one: what its condition asks for is put down
    // for whoever must have it. The keyword games are not about the condition.
    private static void LetAttack(TestGame g, string name)
    {
        var table = Table.Of(g);
        var foes = g.Players.Where(p => !ReferenceEquals(p, table.You)).ToList();
        switch (name)
        {
            case "Ketramose, the New Dawn":
                for (var i = 0; i < 7; i++) g.Place(table.You, "Wastes", ZoneType.Exile);
                break;
            case "Ethereal Whiskergill":
            case "Vodalian Knights":
                foreach (var foe in foes) g.Place(foe, "Island");
                break;
            case "Glacial Crasher":
                g.Place(table.You, "Mountain");
                break;
            case "War Falcon":
                Enabler(g, table.You, CardDefinition.Creature("Probe Knight", "{2}", 1, 1).WithSubtype(Core.Cards.Types.CardSubtype.Knight));
                break;
            case "Warden of the Chained":
                Enabler(g, table.You, CardDefinition.Creature("Probe Ox", "{4}", 4, 4));
                break;
            case "Lurking Green Dragon":
                // Tapped: what it asks for is no blocker in the games.
                foreach (var foe in foes)
                {
                    var flier = Enabler(g, foe, CardDefinition.Creature("Probe Flier", "{2}", 1, 1).WithKeyword("Flying"));
                    using var scope = g.Game.EnterScope();
                    flier.Tap();
                }

                break;
        }
    }

    // CR 301.7a, 702.122a — a Vehicle attacks and blocks only once crewed: at its controller's first main phase priority,
    // by its own installed ability, with one creature of just the power it asks for.
    private static void Crew(TestGame g, Permanent vehicle)
    {
        if (CrewActivation(g, vehicle) is not { } crew) return;
        var you = vehicle.Controller!;
        g.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => crew());
        // CR 117.3c — its controller has priority again with the ability on the stack: what follows waits for it to resolve.
        g.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => PriorityAction.Pass);
    }

    /// <summary>The crew activation of a permanent that is not a creature and has one, with its crew put beside it; else null.</summary>
    private static Func<PriorityAction>? CrewActivation(TestGame g, Permanent vehicle)
    {
        if (vehicle.IsEffectivelyCreature()) return null;
        var (ability, power) = vehicle.Abilities.OfType<ActivatedAbility>()
            .Select(a => (Ability: a, Power: a.Definition is ActivatedAbilityDef { Costs: [CostDef.TapTotalPower tap] } ? tap.Power : 0))
            .SingleOrDefault(a => a.Power > 0);
        if (ability is null) return null;
        var you = vehicle.Controller!;
        var crewmate = Enabler(g, you, CardDefinition.Creature("Probe Crew", "{0}", power, power));
        return () =>
        {
            g.Script(you).QueueChoice(_ => [crewmate]);
            return new PriorityAction.ActivateAbility(ability, []);
        };
    }

    private static Permanent Enabler(TestGame g, Player player, CardDefinitionBuilder definition) =>
        (Permanent)g.Place(player, (Permanent)DefinitionBuild.Build(definition, player));

    internal static Permanent Other(TestGame g, Player player, string name) => (Permanent)g.Place(player, name);

    /// <summary>Whether the printed card has the keyword on any line (reminder text aside).</summary>
    private static bool Prints(string name, string keyword) =>
        FaceCast.Front(EmbeddedCardRepository.Shared.GetByName(name)!).Text.Split('\n')
            .SelectMany(line => Reminder.Replace(line, "").Split([", ", "; "], StringSplitOptions.None))
            .Any(part => string.Equals(part.Trim(), keyword, StringComparison.OrdinalIgnoreCase));

    private static bool CanBlock(string name) =>
        !FaceCast.Front(EmbeddedCardRepository.Shared.GetByName(name)!).Text.Contains("can't block", StringComparison.Ordinal);

    /// <summary>Your foe's 1/1 creatures that can block the card: with flying when
    /// it has flying, two when it has menace.</summary>
    private static List<Permanent> Small(TestGame g, CombatSubject subject) =>
        Enumerable.Range(0, subject.Prints("menace") ? 2 : 1)
            .Select(_ => Other(g, Foe(g), subject.Prints("flying") ? "Suntail Hawk" : "Memnite")).ToList();

    /// <summary>A creature too weak to show the keyword is given +3/+3 by its
    /// controller's Giant Growth before combat.</summary>
    internal static void Strengthen(TestGame g, Permanent card, int atLeast)
    {
        if (card.GetEffectivePower() >= atLeast) return;
        var you = You(g);
        g.Place(you, "Forest");
        var growth = g.Place(you, "Giant Growth", ZoneType.Hand);
        g.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.CastSpell(growth, [card]));
        g.Script(you).QueueTargets([card]);
    }

    /// <summary>What one combat did, and the declarations the game refused.</summary>
    internal sealed record Fought(
        List<CreatureAttacksEvent> Attacks, List<CreatureBlocksEvent> Blocks, List<CombatDamageDealtEvent> Damage,
        IReadOnlyList<ContainedFault> Faults)
    {
        public IReadOnlyList<string> Refused => Faults.Select(f => $"{f.Context}: {f.Exception.Message}").ToList();

        public void AcknowledgeRefusal<TDecision>(Player player, string problem) where TDecision : Decision
        {
            if (Faults is [{ Exception: IllegalAnswerException refusal }]
                && refusal.Refused.Decision is TDecision decision && ReferenceEquals(decision.For, player)
                && refusal.Refused.Check.Problem == problem)
                FailOnUnexpectedContainedFaultAttribute.Acknowledge(refusal);
        }

        public void AcknowledgeFlyingRefusal(Player defender, string blocker, string attacker) =>
            AcknowledgeRefusal<DeclareBlockers>(defender,
                $"{blocker} can't block {attacker}: attacker has flying; blocker lacks flying or reach (CR 509.1b).");

        public bool Attacked(Permanent creature) => Attacks.Any(a => ReferenceEquals(a.Attacker, creature));

        public bool Blocked(Permanent blocker, Permanent attacker) =>
            Blocks.Any(b => ReferenceEquals(b.Blocker, blocker) && ReferenceEquals(b.BlockedAttacker, attacker));

        public int DealtBy(Permanent source, object target) => Damage
            .Where(d => ReferenceEquals(d.Source, source) && (ReferenceEquals(d.TargetCard, target) || ReferenceEquals(d.TargetPlayer, target)))
            .Sum(d => d.Amount);
    }

    /// <summary>One turn of <paramref name="attacker"/>'s: the creatures are
    /// declared as attackers and the blocks as blocks. A declaration the
    /// rules do not allow is refused by the game and reported
    /// (<see cref="Fought.Refused"/>; CR 508.1, 509.1).</summary>
    internal static Task<Fought> Fight(
        TestGame g, Player attacker, IReadOnlyList<Permanent> attackers, params (Permanent Blocker, Permanent Attacker)[] blocks) =>
        Fight(g, attacker, attackers, castDamageToEachOpponent: 0, blocks);

    private static Task<Fought> Fight(TestGame g, Player attacker, IReadOnlyList<Permanent> attackers,
        int castDamageToEachOpponent, params (Permanent Blocker, Permanent Attacker)[] blocks) =>
        FightAt(g, attacker, attackers, null, castDamageToEachOpponent, blocks);

    private static async Task<Fought> FightAt(TestGame g, Player attacker, IReadOnlyList<Permanent> attackers,
        Permanent? attacked, int castDamageToEachOpponent, (Permanent Blocker, Permanent Attacker)[] blocks)
    {
        var defender = attacker == You(g) ? Foe(g) : You(g);
        // The upkeep family plays this separate price. Keep the combat fixture's attackers available.
        g.Services.Triggers.AddAbilitySuppression(attackers, ability =>
            ability is TriggeredAbility { DefinedEffect: EffectDef.CumulativeUpkeep, Source: Permanent source }
            && attackers.Contains(source));

        var attacks = g.Record<CreatureAttacksEvent>();
        var blocked = g.Record<CreatureBlocksEvent>();
        var damage = g.Record<CombatDamageDealtEvent>();
        // With no attackers named, the caller declares them during the turn.
        if (attackers.Count > 0)
            g.Script(attacker).QueueAttackers(new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, (object?)attacked ?? defender)).ToList()));
        g.Script(defender).QueueBlockers(new BlockPlan(blocks.Select(b => new BlockerDeclaration(b.Blocker, b.Attacker)).ToList()));
        // The seats that are in neither side of the combat (CR 802.1); none at two seats.
        var bystanders = Table.Of(g).Bystanders.ToList();
        var bystanderPermanents = bystanders.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>())
            .Select(p => (Card: p, p.IsTapped)).ToArray();
        var before = bystanders.Count == 0 ? null : Snapshot.Of(g);

        if (bystanders.Count > 0)
        {
            var script = g.Script(attacker);
            // Keep the combat observer out of Parapet Thrasher's separate triggered effect (CR 700.2).
            if (attackers.Any(card => card.Name == "Parapet Thrasher"))
                script.QueueMode(2); // Exile the top card of the attacker's library.

            // CR 702.116a. Each Myriad instance offers one copy against each observer.
            var myriadOffers = attackers.Sum(card => card.Abilities.OfType<TriggeredAbility>()
                .Count(trigger => trigger.KeywordName == Myriad.Keyword));
            for (var i = 0; i < myriadOffers * bystanders.Count; i++) script.QueueYesNo(false);
        }

        // A scripted seat's refused declaration is a fault (CR 508.1, 509.1).
        using var faults = EngineDiagnostics.Collect();
        await g.RunTurnAsync(attacker);
        if (bystanders.Count > 0)
        {
            attacks.Should().NotContain(a => !ReferenceEquals(a.DefendingPlayer, defender),
                "the attackers were declared against the chosen defender (CR 508.1b)");
            blocked.Should().NotContain(b => !ReferenceEquals(b.Blocker.Controller, defender),
                "the defending seat declares the blocks (CR 509.1a)");
            var expected = before!.Seats.ToArray();
            var outside = new List<int>();
            foreach (var bystander in bystanders)
            {
                var bystanderSeat = Array.IndexOf(g.Players.ToArray(), bystander);
                outside.Add(bystanderSeat);
                if (castDamageToEachOpponent > 0 && g.Game.AreOpponents(attacker.Id, bystander.Id))
                    expected[bystanderSeat] = expected[bystanderSeat] with { Life = expected[bystanderSeat].Life - castDamageToEachOpponent };
                var bystanderDamage = damage.Where(d => ReferenceEquals(d.TargetPlayer, bystander)
                    || ReferenceEquals(d.TargetCard?.Controller, bystander));
                if (attacks.Any(a => a.Attacker.Name == "Adeline, Resplendent Cathar"))
                {
                    // Adeline's separate attack trigger puts a 1/1 Human into combat against each opponent (CR 508.4).
                    var hit = bystanderDamage.Should().ContainSingle().Which;
                    hit.Source.Name.Should().Be("Human Token");
                    hit.Source.IsToken.Should().BeTrue();
                    hit.Source.Controller.Should().BeSameAs(attacker);
                    hit.TargetPlayer.Should().BeSameAs(bystander);
                    hit.Amount.Should().Be(1);
                    expected[bystanderSeat] = expected[bystanderSeat] with { Life = expected[bystanderSeat].Life - 1 };
                }
                else
                {
                    bystanderDamage.Should().BeEmpty("combat only involves the combatants and the defending player (CR 510.1b–d)");
                }
                // Dragonhawk's separate attack trigger exiles one card (its own power is the only one of 4 or greater),
                // which these games leave there: 2 damage to each opponent at that turn's end step (CR 603.7).
                if (attacks.Any(a => a.Attacker.Name == "Dragonhawk, Fate's Tempest"))
                    expected[bystanderSeat] = expected[bystanderSeat] with { Life = expected[bystanderSeat].Life - 2 };
                // Shroudstomper's separate attack trigger: each opponent loses 2 life (CR 603.2).
                var stompers = attacks.Count(x => x.Attacker.Name == "Shroudstomper");
                expected[bystanderSeat] = expected[bystanderSeat] with { Life = expected[bystanderSeat].Life - 2 * stompers };
                // Poison-Tip Archer's separate trigger: each opponent loses 1 life for each other creature that dies (CR 603.2).
                if (g.Players.Any(p => p.Zones.Battlefield.GetCards().Concat(p.Zones.Graveyard.GetCards()).Any(c => c.Name == "Poison-Tip Archer")))
                {
                    var died = g.Players.SelectMany(p => p.Zones.Graveyard.GetCards())
                        .Count(c => c.Name != "Poison-Tip Archer" && c.HasType(Majik.Core.Cards.Types.CardType.Creature));
                    expected[bystanderSeat] = expected[bystanderSeat] with { Life = expected[bystanderSeat].Life - died };
                }
                // Locthwain Lancer's separate trigger: each opponent loses 1 life when it dies, a nontoken Knight (CR 603.6c).
                var lancers = g.Players.SelectMany(p => p.Zones.Graveyard.GetCards()).Count(c => c.Name == "Locthwain Lancer");
                expected[bystanderSeat] = expected[bystanderSeat] with { Life = expected[bystanderSeat].Life - lancers };
            }
            ScenarioKit.Unchanged(new Snapshot(expected), Snapshot.Of(g), [.. outside]);
            foreach (var (card, wasTapped) in bystanderPermanents)
            {
                card.IsTapped.Should().Be(wasTapped);
                card.WasDealtDamageThisTurn.Should().BeFalse();
            }
        }
        return new Fought(attacks, blocked, damage, faults.Faults);
    }

    private static readonly Dictionary<char, string> BasicFor = new()
    {
        ['W'] = "Plains", ['U'] = "Island", ['B'] = "Swamp", ['R'] = "Mountain", ['G'] = "Forest", ['C'] = "Wastes",
    };

    /// <summary>Basic lands that pay a printed mana cost: one for each
    /// coloured symbol (the first colour of a hybrid one), a Wastes for each
    /// generic mana.</summary>
    private static IEnumerable<string> LandsFor(string? cost)
    {
        foreach (Match symbol in Regex.Matches(cost ?? "", @"\{([^}]+)\}"))
        {
            var s = symbol.Groups[1].Value;
            if (int.TryParse(s, out var generic))
                for (var i = 0; i < generic; i++) yield return "Wastes";
            else if (s != "X")
                yield return BasicFor[s.First(BasicFor.ContainsKey)];
        }
    }
}
