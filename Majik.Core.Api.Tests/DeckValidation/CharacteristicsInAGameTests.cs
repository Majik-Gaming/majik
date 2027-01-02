using Majik.Core.Events;
using Majik.Core.CardText;
using Majik.Core.Effects;
using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.DeckValidation;

/// <summary>
/// #4118 — line 0 of every card in the validated decks: its printed
/// characteristics (CR 109.3) and its cost (CR 601.2f-h), proven in real games
/// with deck-built cards. One proof, driven from the card data: the expected
/// values come from the embedded printed card, the observed ones from a real
/// game (<see cref="GameFacade"/>) and the client's snapshot DTO.
/// <list type="bullet">
/// <item>A spell or nonland permanent card: cast from lands that make exactly
/// its printed cost, it is accepted. On the stack and where it ends up, the
/// snapshot shows the printed name, mana cost, mana value, colours,
/// supertypes, types, subtypes, P/T and loyalty. A permanent enters the
/// battlefield; an instant or sorcery goes to its destination after resolution. One mana short,
/// and the right amount in the wrong colour, it is not offered and a cast is
/// refused.</item>
/// <item>A land: it is played as a land, never cast; a second land in the same
/// turn is not offered (CR 305.2). On the battlefield the snapshot shows its
/// characteristics, and each basic land type gives its mana (CR 305.6).</item>
/// <item>A legendary permanent: with a second one on the battlefield, the
/// legend rule leaves one (CR 704.5j).</item>
/// <item>A split card: in hand it has both halves' characteristics combined
/// (CR 709.4). Each half is cast on its own for exactly its cost, and on the
/// stack it has only that half's characteristics (CR 709.3b). One mana short,
/// or the wrong colour, the half is not offered.</item>
/// </list>
/// The line-0 claims of the validation tables are generated from the same
/// card list (<see cref="Claims"/>): a card claims line 0 only when it is in
/// this proof, not in <see cref="NotYet"/>, and structurally proved
/// (<see cref="PrintedStructure"/>: its built card equals the card data, face by face).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class CharacteristicsInAGameTests
{
    /// <summary>The name the validation tables show for this proof.</summary>
    public const string ProofName = "CharacteristicsInAGameTests.EveryCard_HasItsPrintedCharacteristics_AndCost";

    /// <summary>Cards whose line 0 does not hold yet, one entry per card, sorted
    /// by name, each value starting with its open item (<c>"#1234 reason"</c>).
    /// They are not claimed (#4334). The list is <c>characteristics-not-yet.tsv</c>
    /// (#5828); <see cref="EveryNotYetCard_StillFails"/> takes out what works.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet =
        ExceptionList.Texts("Majik.Core.Api.Tests/DeckValidation/characteristics-not-yet.tsv");

    private static readonly EmbeddedCardRepository Repo = new();

    /// <summary>Every card of the validated decks, every card outside them
    /// that a <see cref="ValidatesAttribute"/> claims a line of (#4886: a
    /// card's done record needs its line 0 too), the cards whose rules text
    /// families claim in full (#4888), eligible cards with no rules text (#5374),
    /// and their reversible printings (#5378).</summary>
    public static IReadOnlyList<string> AllCards() => Listed.Value;

    private static readonly Lazy<IReadOnlyList<string>> Listed = new(() => OutsideAnyTest.Run(ListCards));

    private static IReadOnlyList<string> ListCards()
    {
        var cards = AllPrintedCards();
        return cards.Concat(Repo.Search(null, implementedOnly: false, limit: int.MaxValue)
                .Where(r => CardItPrints(r) is { } printed && cards.Contains(printed, StringComparer.Ordinal)).Select(r => r.Name))
            .Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList().AsReadOnly();
    }

    /// <summary>The card a reversible printing prints on both sides (pool row "Mountain // Mountain",
    /// layout reversible_card): a game builds it as that card, so its record is that card's, and its
    /// cast-and-pass game is that card's. Null for any other row.</summary>
    public static string? CardItPrints(CardEntity row) =>
        row.Layout == "reversible_card" && row.Faces.Count >= 2 && row.Faces.All(f => f.Name == row.Faces[0].Name) && row.Name != row.Faces[0].Name
            ? row.Faces[0].Name : null;

    private static IReadOnlyList<string> AllPrintedCards() =>
        Majik.Core.Api.Tests.DeckValidation.DeckValidation.Decks
            .SelectMany(Majik.Core.Api.Tests.DeckValidation.DeckValidation.Cards)
            .Concat(Majik.Core.Api.Tests.DeckValidation.DeckValidation.Attributed().Select(a => a.Item1.Card))
            .Concat(OnlyLineZero)
            .Concat(Majik.Core.Api.Tests.Families.FamilyRegistry.CardsMadeOfFamilies())
            .Concat(Majik.Core.Api.Tests.Families.FamilyCards.WithoutRulesText().Select(c => c.Name))
            .Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();

    /// <summary>Cards outside the validated decks with no rules text: line 0
    /// is all there is to prove (#4886). One entry per card, sorted.</summary>
    public static readonly string[] OnlyLineZero =
    [
        "Phyrexian Walker",
    ];

    /// <summary>The line-0 claims this proof makes.
    /// A card claims it only when its structure is proved too: every face of the card data is built, and
    /// equal to it (<see cref="PrintedStructure"/>, #5378).</summary>
    public static IEnumerable<string> Claims() => AllCards().Where(c => !NotYet.ContainsKey(c) && PrintedStructure.IsProved(c));

    // A short regression selection for the client labels, including both punctuation marks.
    [Theory]
    [InlineData("Urza's Mine")]
    [InlineData("Urza's Power Plant")]
    [InlineData("Urza's Tower")]
    public Task PrintedLandSubtypeMatchesTheDeckBuiltSnapshot(string name) =>
        EveryCard_HasItsPrintedCharacteristics_AndCost(name);

    // The adventurer cards a game builds with their insets. No record claims one yet, so the pool theory plays none.
    [Theory]
    [InlineData("Bonecrusher Giant // Stomp")]
    [InlineData("Brazen Borrower // Petty Theft")]
    [InlineData("Embereth Shieldbreaker // Battle Display")]
    [InlineData("Lovestruck Beast // Heart's Desire")]
    [InlineData("Mosswood Dreadknight // Dread Whispers")]
    [InlineData("Murderous Rider // Swift End")]
    public Task AnAdventurerCardIsCastAsEachFace(string name) => EveryCard_HasItsPrintedCharacteristics_AndCost(name);

    public static TheoryData<string> Cards() => Half(0);

    /// <summary>The cards <see cref="CharacteristicsInAGameTestsSecondHalf"/> plays.</summary>
    public static TheoryData<string> TheOtherCards() => Half(1);

    // Every second card of the sorted list: the halves take about the same time.
    private static TheoryData<string> Half(int half)
    {
        var data = new TheoryData<string>();
        foreach (var c in Claims().Where((_, index) => index % 2 == half)) data.Add(c);
        return data;
    }

    // Half of the cards; the other half is CharacteristicsInAGameTestsSecondHalf's, in another CI leg.
    [SlicedTheory(CardRows = true)]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task EveryCard_HasItsPrintedCharacteristics_AndCost(string name)
    {
        // A reversible printing is played as the card it prints twice.
        var row = Repo.GetByName(name) ?? throw new InvalidOperationException(name);
        var printed = Printed.Of(CardItPrints(row) is { } twice ? Repo.GetByName(twice)! : row);
        if (printed.Faces is { } faces)
        {
            SplitCardInHand(printed);
            foreach (var half in faces)
            {
                await CastHalfForExactlyItsCost(printed, half);
                if (half.XSymbols == 0)
                    await HalfNotCastable(printed, half, OneShort(half), "one mana short");
                if (WrongMana(half) is { } wrongHalf)
                    await HalfNotCastable(printed, half, wrongHalf, "the right amount of unsuitable mana");
            }
        }
        else if (printed.Types.Contains("Land"))
        {
            await LandIsPlayedAsALand(printed);
        }
        else if (string.IsNullOrEmpty(printed.ManaCost))
        {
            // CR 118.6: an absent mana cost cannot be paid, even with an empty payment.
            await NotCastable(printed, [], "it has no mana cost");
        }
        else
        {
            await CastForExactlyItsCost(printed);
            // A Phyrexian pip may be paid with 2 life instead of mana (CR 107.4f): a cost with one is castable a mana short.
            // A card that costs {0} has no smaller payment: it is cast with no mana at all (#4910).
            if (!(printed.ManaCost ?? "").Contains("/P", StringComparison.Ordinal) && PayingLands(printed).Count > 0)
            {
                await NotCastable(printed, WithoutAlternative(printed, OneShort(printed)), "one mana short");
                if (WrongMana(printed) is { } wrong)
                    await NotCastable(printed, WithoutAlternative(printed, wrong), "the right amount of unsuitable mana");
            }
        }
        if (printed.Inset is { } inset)
        {
            await CastInsetForExactlyItsCost(printed, inset);
            // With X, one mana short still pays X = 0 (CR 107.3).
            if (inset.XSymbols == 0) await InsetNotCastable(printed, inset, OneShort(inset), "one mana short");
            if (WrongMana(inset) is { } wrongInset)
                await InsetNotCastable(printed, inset, wrongInset, "the right amount of unsuitable mana");
        }
        if (printed.IsPermanent && printed.Supertypes.Contains("Legendary"))
            await LegendRuleLeavesOne(printed);
    }

    [Theory]
    [InlineData("Arcum's Astrolabe")]
    [InlineData("Icehide Golem")]
    public void SnowCosts_SelectASnowLand(string name)
    {
        var printed = Printed.Of(Repo.GetByName(name)!);
        PayingLands(printed).Should().Equal("Snow-Covered Island");
    }

    [Fact]
    public async Task SnowCosts_RequireManaFromASnowLand()
    {
        var printed = Printed.Of(Repo.GetByName("Arcum's Astrolabe")!);
        await CastForExactlyItsCost(printed);
        await NotCastable(printed, ["Island"], "the same mana from a nonsnow source (CR 107.4h)");
        await NotCastable(printed, [], "one mana short");
    }

    /// <summary>A card listed in <see cref="NotYet"/> whose line 0 holds now is
    /// claimed by nobody until its entry is gone: the list is exact.</summary>
    [Fact]
    public async Task EveryNotYetCard_StillFails()
    {
        var works = new List<string>();
        foreach (var name in NotYet.Keys)
        {
            try
            {
                await EveryCard_HasItsPrintedCharacteristics_AndCost(name);
                works.Add(name);
            }
            catch (Exception) { /* as listed */ }
        }

        works.Should().BeEmpty("a card whose line 0 holds leaves characteristics-not-yet.tsv");
    }

    /// <summary>The smallest attack that obeys what the printed card requires of the attacker's seat (CR 508.1d).</summary>
    internal static void AnswerRequiredAttacks(LiveTable t) => t.AttackAnswer ??= p =>
    {
        if (p.RequirementsToObey is not > 0) return null;
        var active = t.Facade.Seats.Single(seat => seat.Id == p.PlayerId);
        var services = t.Facade.Services;
        var request = new AttackRequest(active, CombatDeclarationRules.EligibleAttackers(active, t.Facade.Seats, services.Effects),
            t.Facade.Seats, services.Effects, services.AttackRestrictions);
        return new DeclareAttackersCommand(request.Repair(CombatPlan.None).Attackers.Select(attack =>
            new AttackerDeclarationDto(attack.Attacker.InstanceId, attack.DefendingPlayerOrPlaneswalker is Player seat
                ? seat.Id : ((Permanent)attack.DefendingPlayerOrPlaneswalker).InstanceId)).ToArray());
    };

    // ── spells and nonland permanents ───────────────────────────────────

    // CR 603.8, 205.1a: the caster's empty hand can already have turned the enchantment into its creature.
    private static bool TookItsOtherForm(FaceDef? face, ICard card) =>
        card is Permanent permanent && permanent.IsEffectivelyCreature()
        && face?.Abilities.OfType<TriggeredAbilityDef>().Any(frame =>
            frame is { When: TriggerDef.ControlState, Effect: EffectDef.BecomeForm { Type: CardType.Creature } }) == true;

    private static bool HasDepartureTrigger(FaceDef? face, ZoneType destination, bool diedAtEndStep = false) =>
        face is not null && face.Abilities.OfType<TriggeredAbilityDef>().Any(frame =>
            frame is { When: TriggerDef.ControlState or TriggerDef.EachPlayerStep { Step: StepStateType.End },
                Effect: EffectDef.SacrificeSource } && destination == ZoneType.Graveyard
            || frame is { When: TriggerDef.EachPlayerStep { Step: StepStateType.End },
                Effect: EffectDef.ReturnSelfToOwnersHand } && destination == ZoneType.Hand
            // CR 513.2, 701.8a: a source can belong to the group its own end-step trigger destroys.
            || diedAtEndStep && destination == ZoneType.Graveyard && frame is
            {
                When: TriggerDef.EachPlayerStep { Step: StepStateType.End }, If: null,
                Effect: EffectDef.Destroy
                {
                    OnlyWithManaValue: null,
                    Who: Affected.Each { ManaValue: null, Filter: ZoneSelector
                    {
                        Zone: ZoneType.Battlefield, Filter: ObjectFilter.HasCardSubtype { Subtype: var subtype }
                    } }
                }
            } && face.Printed.Subtypes.Contains(subtype));

    [Theory]
    [InlineData(CardSubtype.Wizard, true, true)]
    [InlineData(null, true, false)]
    [InlineData(CardSubtype.Goblin, true, false)]
    [InlineData(CardSubtype.Wizard, false, false)]
    public void DestructionAtEndStepNeedsATriggerThatDestroysTheSourcesGroup(
        CardSubtype? destroyed, bool diedAtEndStep, bool expected)
    {
        var printed = new PrintedFace("Fixture", "{1}{U}", Seq.Of(CardType.Creature), Seq.Of(CardSubtype.Wizard),
            Power: 2, Toughness: 2);
        Seq<AbilityDef> abilities = default;
        if (destroyed is { } subtype)
        {
            var targets = new ZoneSelector(ZoneType.Battlefield, new ObjectFilter.HasCardSubtype(subtype));
            var effect = new EffectDef.Destroy(new Affected.Each(targets));
            abilities = Seq.Of<AbilityDef>(new TriggeredAbilityDef(new TriggerDef.EachPlayerStep(StepStateType.End), effect));
        }

        HasDepartureTrigger(new FaceDef(printed, abilities), ZoneType.Graveyard, diedAtEndStep).Should().Be(expected);
    }

    private static async Task CastForExactlyItsCost(Printed printed)
    {
        var t = Table(printed, PayingLands(printed));
        var card = t.In(t.Alice, ZoneType.Hand, printed.Name);
        // A newly cast creature with haste can already have a binding attack requirement (CR 508.1d, 702.10).
        AnswerRequiredAttacks(t);
        // A card whose own ability changes its characteristics off the
        // battlefield (Grist, #4171) shows them in hand too.
        if (printed.OffBattlefield is not null || printed.IsFlip)
            Matches(t.Facade.GetStateFor(t.Alice.Id)!.Players.Single(p => p.Id == t.Alice.Id).Hand.Cards.Single(c => c.InstanceId == card.InstanceId),
                printed, stackX: null, where: "in hand");
        var x = printed.XSymbols > 0 ? 1 : (int?)null;
        t.XAnswer = x;
        bool? offered = null;
        CardSnapshotDto? onStack = null;
        var sent = false;
        var casterIsActive = !NeedsOwnBlocker(printed);
        var first = SpellToAnswer(t, printed);
        var recentTarget = RecentTargetFixture(t, printed);
        t.Observe += p =>
        {
            first.ObserveAbility();
            t.ModeAnswer = first.CounterMode(p);
        };
        // CR 614.12, 707.5: line 0 shows the card as printed, so the player of a card that may enter as a copy copies nothing.
        var mayCopy = FamilyRegistry.LineFamily("enters-as-copy").LinesOf(printed.Name).Any();
        if (mayCopy)
            t.ChoiceAnswer = p => p.Label?.Contains("enter as a copy", StringComparison.Ordinal) == true
                ? new ChoiceCommand(p.ChoiceView!.Kind, []) : null;
        // CR 601.2c: with nothing else to destroy or exile, "up to" takes no target rather than the card itself.
        if (DestroysUpToOneOnEntry().IsMatch(Repo.GetByName(printed.Name)?.OracleText ?? "")) t.DeclineTargets = true;

        var face = NamedCardFactory.DeclaredDefinitionOf(printed.Name)?.Faces[0];
        var sacrificesOnDecline = SacrificesWhenEntryPriceDeclined(face);
        // CR 603.5, 118.5, 118.12a: decline the optional exile, entry sacrifice price, or counter payment.
        if (sacrificesOnDecline || CounterSpellGame.OffersCounterPayment(face?.Spell?.Effect)
            || MayExileACreatureOnEntry().IsMatch(Repo.GetByName(printed.Name)?.OracleText ?? ""))
            t.YesNoAnswer = false;

        CardSnapshotDto? asEntered = null;
        CastBoard boardOnEntry = default;
        var returnedAtOwnEndStep = false;
        var diedAtEndStep = false;
        t.Facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (!ReferenceEquals(move.Card, card)) return;
            if (move.FromZone == ZoneType.Battlefield && t.Facade.CurrentPhase == StepStateType.End)
            {
                if (move.ToZone == ZoneType.Hand && t.AliceTurn) returnedAtOwnEndStep = true;
                if (move.ToZone == ZoneType.Graveyard) diedAtEndStep = true;
            }
            if (move.ToZone != ZoneType.Battlefield) return;
            asEntered = Snapshot(t, card);
            boardOnEntry = Board(t);
        });

        GameCommand? Alice(PromptDto p)
        {
            if (t.AliceTurn != casterIsActive || !AtCastStep(t, printed)) return null;
            if (first.Cast(t) is { } before) return before;
            if (recentTarget?.Zone == ZoneType.Hand) return LiveTable.Cast(recentTarget);
            if (!sent && t.StackCount == first.StackBefore)
            {
                first.PreferStackTarget(t);
                offered = IsOffered(p, card, printed);
                sent = true;
                return LiveTable.Cast(card, x);
            }
            if (onStack is null && t.StackCount > 0)
                onStack = t.Facade.GetStateFor(t.Alice.Id)!.Stack.FirstOrDefault(s => s.Card?.InstanceId == card.InstanceId)?.Card;
            return null;
        }

        await t.RunAsync(Alice, p => first.Activate(t, printed, p), firstPlayerSlot: casterIsActive ? 0 : 1);
        t.Problems.Should().BeEmpty($"{printed.Name} is cast with lands that make its price here");
        first.WasAnswered(t, printed);
        offered.Should().BeTrue($"{printed.Name} is offered with lands that make its price here");
        onStack.Should().NotBeNull($"{printed.Name} was on the stack");
        Matches(onStack!, printed, stackX: x, where: "on the stack");

        // CR 603.3d, 608.2d, 513.2: check the characteristics when the permanent entered if its own trigger returned it.
        var hasEndStepReturn = face?.Abilities.Any(ability => ability is TriggeredAbilityDef
            { When: TriggerDef.YourStep { Step: StepStateType.End }, Effect: EffectDef.ReturnSelfToOwnersHand }) == true;
        var hasCoinReturn = face?.Abilities.Any(ability => ability is TriggeredAbilityDef
            { When: TriggerDef.EntersSelf, Effect: EffectDef.FlipCoins coin }
            && coin.Clauses.Any(clause => clause.Effect is EffectDef.ReturnSelfToOwnersHand)) == true;
        if (printed.IsPermanent && card.Zone == ZoneType.Hand && (hasEndStepReturn && returnedAtOwnEndStep
            || hasCoinReturn || ReturnsItselfOnEntry().IsMatch(EmbeddedCardRepository.Shared.GetByName(printed.Name)!.OracleText ?? "")))
        {
            asEntered.Should().NotBeNull($"{printed.Name} entered before it was returned");
            Matches(asEntered!, printed, stackX: null, where: "on the battlefield", ownStatic: OwnStatic(printed, asEntered!.Tapped, boardOnEntry));
        }
        else if (sacrificesOnDecline)
        {
            asEntered.Should().NotBeNull($"{printed.Name} entered before the sacrifice");
            Matches(asEntered!, printed, stackX: null, where: "on the battlefield", ownStatic: OwnStatic(printed, asEntered!.Tapped, boardOnEntry));
            card.Zone.Should().Be(ZoneType.Graveyard, $"{printed.Name} is sacrificed after declining its entry price (CR 701.21a)");
        }
        else if (printed.IsPermanent && (HasDepartureTrigger(face, card.Zone, diedAtEndStep) || TookItsOtherForm(face, card)))
        {
            // The line is checked when the permanent enters, before its own state or end-step trigger removes or changes it.
            asEntered.Should().NotBeNull($"{printed.Name} entered before its own trigger resolved");
            Matches(asEntered!, printed, stackX: null, where: "on the battlefield",
                ownStatic: OwnStatic(printed, asEntered!.Tapped, boardOnEntry));
        }
        else if (mayCopy && printed.Toughness == 0)
        {
            asEntered.Should().NotBeNull($"{printed.Name} entered");
            Matches(asEntered!, printed, stackX: null, where: "on the battlefield");
            card.Zone.Should().Be(ZoneType.Graveyard, $"{printed.Name} copied nothing and has toughness 0 (CR 704.5f)");
        }
        else if (printed.XSymbols == 0 && printed.Toughness == 0 && asEntered is { Toughness: <= 0 }
            && (NamedCardFactory.DeclaredDefinitionOf(printed.Name)?.Faces[0].Abilities.Any(ability =>
                    // CR 702.44a: sunburst gives nothing for a cost paid with no coloured mana.
                    ability is OwnEntryCountersDef or AbilityDef.Keyword { Name: "Sunburst" }) == true
                || Repo.GetByName(printed.Name)?.OracleText?.Contains(" enters with ", StringComparison.Ordinal) != true))
        {
            Matches(asEntered, printed, stackX: null, where: "on the battlefield");
            card.Zone.Should().Be(ZoneType.Graveyard, $"{printed.Name} entered at toughness 0 (CR 704.5f)");
        }
        else if (printed.IsPermanent)
        {
            card.Zone.Should().Be(ZoneType.Battlefield, $"{printed.Name} is a permanent spell and enters the battlefield (CR 608.3)");
            // CR 702.26b,d. The live battlefield excludes a card that phased out after entering.
            if (card is Permanent { IsPhasedOut: true })
            {
                asEntered.Should().NotBeNull($"{printed.Name} entered before phasing out");
                Matches(asEntered!, printed, stackX: null, where: "on the battlefield", ownStatic: OwnStatic(printed, asEntered!.Tapped, boardOnEntry));
                return;
            }

            var counters = card is Permanent perm
                ? perm.Counters.Count(CounterType.PlusOnePlusOne) - perm.Counters.Count(CounterType.MinusOneMinusOne)
                : 0;
            // CR 111.10j, 613.4b: a card whose own enters ability put a Cursed Role on it
            // (Cursed Courtier) has base power and toughness 1/1 from then on.
            var cursed = card is Permanent host && host.Attachments.Any(a => a.IsToken && a.Name == Majik.Core.Tokens.PredefinedToken.CursedRole.TokenName);
            var snapshot = Snapshot(t, card);
            // CR 701.54b–c: the Ring-bearer gains legendary after entering.
            if (card is Permanent bearer && t.Alice.Ring?.IsRingBearer(bearer) == true)
            {
                Assert.Contains("Legendary", snapshot.Supertypes ?? []);
                Assert.NotNull(asEntered);
                snapshot = snapshot with { Supertypes = asEntered.Supertypes };
            }

            Matches(snapshot, printed, stackX: null, where: "on the battlefield", counters: counters,
                setBase: cursed ? (1, 1) : null, ownStatic: OwnStatic(printed, snapshot.Tapped, Board(t), entryTriggersResolved: true));
        }
        else
        {
            var (zone, why) = AfterResolving(printed);
            card.Zone.Should().Be(zone, why);
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(
        @"^(When [^\n]+? enters( and whenever you cast [^,\n]+)?|At the beginning of your end step), (you may )?return (?![^.\n]*\b(another|other|card)\b)[^.\n]* to (its|their) owner('s|s') hands?",
        System.Text.RegularExpressions.RegexOptions.Multiline)]
    private static partial System.Text.RegularExpressions.Regex ReturnsItselfOnEntry();

    [System.Text.RegularExpressions.GeneratedRegex(
        @"\bWhen [^\n]+? enters, you may exile target (?![^.\n]*\b(another|other)\b)[^.\n]*\bcreature\b")]
    private static partial System.Text.RegularExpressions.Regex MayExileACreatureOnEntry();

    [System.Text.RegularExpressions.GeneratedRegex(@"^When [^\n]+? enters, (destroy up to (one|three)|exile up to two) target ",
        System.Text.RegularExpressions.RegexOptions.Multiline)]
    private static partial System.Text.RegularExpressions.Regex DestroysUpToOneOnEntry();

    /// <summary>Where an instant or sorcery goes as it resolves: its owner's
    /// graveyard (CR 608.2n), unless its own text puts it elsewhere ("Shuffle
    /// Green Sun's Zenith into its owner's library").</summary>
    private static (ZoneType Zone, string Why) AfterResolving(Printed printed)
    {
        var row = Repo.GetByName(printed.Name);
        if (row is not null && ReboundKeywordProofTests.HasPrintedRebound(row))
            return (ZoneType.Exile, $"{printed.Name} rebounds from the hand (CR 702.88a)");
        var text = row?.OracleText ?? "";
        if (text.Contains($"{printed.Name} into its owner's library", StringComparison.Ordinal))
            return (ZoneType.Library, $"{printed.Name}'s own text shuffles it into its owner's library");
        if (text.Contains($"Exile {printed.Name}", StringComparison.Ordinal))
            return (ZoneType.Exile, $"{printed.Name}'s own text exiles it");
        if (row is not null && PrintedLines.Of(row).Any(line => line.Text == "End the turn."))
            return (ZoneType.Exile, $"ending the turn exiles {printed.Name} with the rest of the stack (CR 725.1b)");
        return (ZoneType.Graveyard, $"{printed.Name} is an instant or sorcery and goes to the graveyard (CR 608.2n)");
    }

    // The card can be listed for another way to cast or a special action (CR 118.9, 716.3, 721.3, 702.62a).
    private static bool IsOffered(PromptDto p, ICard card, Printed printed) =>
        printed.Inset is null && !string.IsNullOrEmpty(printed.ManaCost) && card is not Card { PrintedSuspend: not null }
            && TurnCastPrice.On(card) is null
        ? p.LegalActions?.CastableCardIds?.Contains(card.InstanceId) == true
        : p.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == card.InstanceId && o.Kind == "Normal") == true;

    private static async Task NotCastable(Printed printed, IReadOnlyList<string> lands, string why)
    {
        var t = Table(printed, lands);
        var card = t.In(t.Alice, ZoneType.Hand, printed.Name);
        // CR 702.132a: this fixture measures the printed price without mana from a helper.
        if (Majik.Core.Game.Casting.Assist.Has(card))
            foreach (var source in t.Bob.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(permanent => permanent.Abilities.OfType<IManaAbility>().Any()))
                source.Tap();
        if (string.IsNullOrEmpty(printed.ManaCost))
            Matches(t.Facade.GetStateFor(t.Alice.Id)!.Players.Single(p => p.Id == t.Alice.Id).Hand.Cards.Single(c => c.InstanceId == card.InstanceId),
                printed, stackX: null, where: "in hand");
        var x = printed.XSymbols > 0 ? 1 : (int?)null;
        t.XAnswer = x;
        bool? offered = null;
        var sent = false;
        var casterIsActive = !NeedsOwnBlocker(printed);
        // When X = 1 is outside the offer, decline the cast rather than let the
        // harness answer the still-open prompt with its default smaller X.
        t.CancelAt = p => sent && x is { } requested && p.MaxX is { } max && max < requested
            && p.ExpectedKinds.Contains(nameof(ChooseXCommand));
        var first = SpellToAnswer(t, printed);
        var recentTarget = RecentTargetFixture(t, printed);

        await t.RunAsync(p =>
        {
            if (t.AliceTurn != casterIsActive || !AtCastStep(t, printed)) return null;
            if (first.Cast(t) is { } before) return before;
            if (recentTarget?.Zone == ZoneType.Hand) return LiveTable.Cast(recentTarget);
            if (sent || t.StackCount != first.StackBefore) return null;
            sent = true;
            offered = IsOffered(p, card, printed);
            return LiveTable.Cast(card, x);
        }, p => first.Activate(t, printed, p), firstPlayerSlot: casterIsActive ? 0 : 1);

        if (printed.XSymbols == 0 || why != "one mana short")
            offered.Should().BeFalse($"{printed.Name} is not offered: {why} ({string.Join(", ", lands)} for {printed.ManaCost})");
        // With X, one mana short still pays X = 0 (CR 107.3), so the card may
        // be offered; the cast with X = 1 is refused.
        card.Zone.Should().Be(ZoneType.Hand, $"a cast of {printed.Name} with X = {x} is refused: {why}");
        t.Problems.Where(p => !p.Contains("rejected", StringComparison.Ordinal)).Should().BeEmpty();
    }

    // ── split cards (CR 709) ────────────────────────────────────────────

    private static void SplitCardInHand(Printed whole)
    {
        var t = Table(whole, Array.Empty<string>());
        var card = t.In(t.Alice, ZoneType.Hand, whole.Faces![0].Name);
        var me = t.Facade.GetStateFor(t.Alice.Id)!.Players.Single(p => p.Id == t.Alice.Id);
        var snap = me.Hand.Cards.Single(c => c.InstanceId == card.InstanceId);
        Matches(snap, whole, stackX: null, where: "in hand (both halves combined, CR 709.4)");
    }

    private static async Task CastHalfForExactlyItsCost(Printed whole, Printed half)
    {
        var (t, opponentCast) = SplitHalfTable(whole, half, PayingLands(half));
        using var facade = t.Facade;
        var card = t.In(t.Alice, ZoneType.Hand, whole.Faces![0].Name);
        t.XAnswer = half.XSymbols > 0 ? 1 : null;
        bool? offered = null;
        CardSnapshotDto? onStack = null;
        var sent = false;

        GameCommand? Alice(PromptDto p)
        {
            if (!t.AliceTurn || !t.IsMain) return null;
            if (!sent && t.StackCount == (opponentCast is null ? 0 : 1))
            {
                sent = true;
                var option = HalfOption(p, card, half);
                offered = option is not null;
                return option is null ? null : new CastSpellCommand(card.InstanceId, Array.Empty<Guid>(), null, null, option.Id);
            }
            if (onStack is null && t.StackCount > 0)
                onStack = t.Facade.GetStateFor(t.Alice.Id)!.Stack.FirstOrDefault(s => s.Card?.InstanceId == card.InstanceId)?.Card;
            return null;
        }

        await t.RunAsync(Alice, opponentCast, maxTurns: 1);

        t.Problems.Should().BeEmpty($"{half.Name} is cast for exactly its printed cost");
        offered.Should().BeTrue($"{half.Name} is offered with lands that make {half.ManaCost}");
        onStack.Should().NotBeNull($"{half.Name} was on the stack");
        Matches(onStack!, half, stackX: t.XAnswer, where: "on the stack (only the cast half, CR 709.3b)");
        card.Zone.Should().Be(ZoneType.Graveyard, $"{whole.Name} is an instant or sorcery and goes to the graveyard (CR 608.2n)");
    }

    private static async Task HalfNotCastable(Printed whole, Printed half, IReadOnlyList<string> lands, string why)
    {
        var (t, opponentCast) = SplitHalfTable(whole, half, lands);
        using var facade = t.Facade;
        var card = t.In(t.Alice, ZoneType.Hand, whole.Faces![0].Name);
        bool? offered = null;

        await t.RunAsync(p =>
        {
            if (offered is not null || !t.AliceTurn || !t.IsMain || t.StackCount != (opponentCast is null ? 0 : 1)) return null;
            offered = HalfOption(p, card, half) is not null;
            return null;
        }, opponentCast, maxTurns: 1);

        offered.Should().BeFalse($"{half.Name} is not offered: {why} ({string.Join(", ", lands)} for {half.ManaCost})");
        card.Zone.Should().Be(ZoneType.Hand);
        t.Problems.Should().BeEmpty();
    }

    private static CastOptionDto? HalfOption(PromptDto p, ICard card, Printed half) =>
        p.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == card.InstanceId && o.Label == $"Cast {half.Name}");

    private static (LiveTable Table, Func<PromptDto, GameCommand?>? OpponentCast) SplitHalfTable(
        Printed whole, Printed half, IReadOnlyList<string> lands)
    {
        var text = Repo.GetByName(whole.Name)!.Faces.FirstOrDefault(face => face.Name == half.Name)?.OracleText;
        if (text?.StartsWith("Counter target activated or triggered ability", StringComparison.Ordinal) == true)
        {
            var abilityTable = Table(whole, lands, CounterAbilityGame.PumpSource, "Mountain");
            var answer = new Answered(null, source: (Permanent)abilityTable.In(abilityTable.Bob, ZoneType.Battlefield,
                CounterAbilityGame.PumpSource));
            return (abilityTable, p => answer.Activate(abilityTable, half, p));
        }
        if (text?.Contains("target creature you control", StringComparison.OrdinalIgnoreCase) == true)
            return (LiveTable.Create(new Seat(Hand: [whole.Name], Battlefield: [.. lands, "Grizzly Bears"]), new Seat()), null);
        if (text?.Contains("target instant or sorcery spell", StringComparison.OrdinalIgnoreCase) != true)
            return (Table(whole, lands, "Glorious Anthem", "Air Elemental", "Taiga"), null);

        var table = LiveTable.Create(new Seat(Hand: [whole.Name], Battlefield: [.. lands]),
            new Seat(Hand: ["Shock"], Battlefield: ["Mountain"]));
        var offeredSpell = table.In(table.Bob, ZoneType.Hand, "Shock");
        return (table, p => table.IsMain && table.StackCount == 0
            && p.LegalActions?.CastOptions?.FirstOrDefault(way => way.CardInstanceId == offeredSpell.InstanceId) is { } option
            ? new CastSpellCommand(offeredSpell.InstanceId, [], null, null, option.Id)
            : null);
    }

    // ── adventurer cards (CR 716, 721) ──────────────────────────────────

    // CR 716.3b, 721.3b. The spell has only the inset's characteristics.
    private static async Task CastInsetForExactlyItsCost(Printed front, Printed inset)
    {
        var t = Table(front, PayingLands(inset), "Grizzly Bears");
        var card = t.In(t.Alice, ZoneType.Hand, front.Name);
        CastOptionDto? option = null;
        CardSnapshotDto? onStack = null;
        var sent = false;

        GameCommand? Alice(PromptDto p)
        {
            if (!t.AliceTurn || !t.IsMain) return null;
            if (!sent && t.StackCount == 0)
            {
                sent = true;
                option = InsetOption(p, card, inset);
                return option is null ? null : new CastSpellCommand(card.InstanceId, Array.Empty<Guid>(), null, null, option.Id);
            }
            if (onStack is null && t.StackCount > 0)
                onStack = t.Facade.GetStateFor(t.Alice.Id)!.Stack.FirstOrDefault(s => s.Card?.InstanceId == card.InstanceId)?.Card;
            return null;
        }

        await t.RunAsync(Alice, maxTurns: 1);

        t.Problems.Should().BeEmpty($"{inset.Name} is cast for exactly its printed cost");
        option.Should().NotBeNull($"{inset.Name} is offered with lands that make {inset.ManaCost}");
        onStack.Should().NotBeNull($"{inset.Name} was on the stack");
        Matches(onStack!, inset, stackX: null, where: "on the stack (the inset, CR 716.3b, 721.3b)");
        // As it resolves an Omen is shuffled into its owner's library and an Adventure is exiled (CR 721.3, 716.3d).
        var (zone, player) = (card.Zone, t.Facade.GetStateFor(t.Alice.Id)!.Players.Single(p => p.Id == t.Alice.Id));
        if (inset.Subtypes.Contains("Omen"))
        {
            zone.Should().Be(ZoneType.Library, $"{inset.Name} is an Omen");
            return;
        }
        zone.Should().Be(ZoneType.Exile, $"{inset.Name} is an Adventure");
        Matches(player.Exile.Cards.Single(c => c.InstanceId == card.InstanceId), front, stackX: null, where: "in exile (the front, CR 716.4)");
    }

    private static async Task InsetNotCastable(Printed front, Printed inset, IReadOnlyList<string> lands, string why)
    {
        var t = Table(front, lands, "Grizzly Bears");
        var card = t.In(t.Alice, ZoneType.Hand, front.Name);
        bool? offered = null;

        await t.RunAsync(p =>
        {
            if (offered is not null || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            offered = InsetOption(p, card, inset) is not null;
            return null;
        }, maxTurns: 1);

        offered.Should().BeFalse($"{inset.Name} is not offered: {why} ({string.Join(", ", lands)} for {inset.ManaCost})");
        t.Problems.Should().BeEmpty();
    }

    private static CastOptionDto? InsetOption(PromptDto p, ICard card, Printed inset) =>
        p.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == card.InstanceId
            && o.Label.StartsWith($"Cast {inset.Name} (", StringComparison.Ordinal));

    // ── lands ───────────────────────────────────────────────────────────

    private static bool SacrificesWhenEntryPriceDeclined(FaceDef? face) => face?.Abilities.Any(ability =>
        ability is TriggeredAbilityDef
        {
            When: TriggerDef.EntersSelf, If: null,
            Effect: EffectDef.MayPay
            {
                Form: EffectDef.PaymentForm.Unless, Price: CostDef.Sacrifice or CostDef.ReturnPermanents,
                Otherwise: EffectDef.SacrificeSource,
            },
        }) == true;

    private static async Task LandIsPlayedAsALand(Printed printed)
    {
        // #4999 — a land whose own enters ability returns a land returns itself
        // when it is the only one: another land is there for it to return.
        var words = Repo.GetByName(printed.Name)?.OracleText ?? "";
        var returnsALand = words.Contains(Majik.Core.CardText.LandEntersReturnALandFamily.Line, StringComparison.Ordinal);
        var paysToStay = words.Contains("sacrifice it unless you pay {1}", StringComparison.Ordinal);
        // CR 305.7: a land that adds a basic type to every land adds it to itself after it enters.
        var selfGranted = words.Split('\n').Where(line => line.StartsWith("Each land is ", StringComparison.Ordinal)
                && line.Contains(" in addition to its other ", StringComparison.Ordinal))
            .SelectMany(StaticBaseAndTypeLinesInAGameTests.BasicLandTypesIn).Select(SubtypeNames.Printed).ToArray();
        var t = LiveTable.Create(
            new Seat(Hand: new[] { printed.Name, "Wastes" }, Battlefield: returnsALand || paysToStay ? new[] { "Wastes" } : []), new Seat());
        if (paysToStay) t.YesNoAnswer = true;
        if (returnsALand) t.PreferTargets.Add(t.Alice.Zones.Battlefield.GetCards().Single().InstanceId);
        var land = t.In(t.Alice, ZoneType.Hand, printed.Name);
        var face = (land as Card)?.Definition?.Faces[0];
        var sacrificesOnDecline = SacrificesWhenEntryPriceDeclined(face);
        if (sacrificesOnDecline) t.YesNoAnswer = false;
        CardSnapshotDto? asEntered = null;
        t.Facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (ReferenceEquals(move.Card, land) && move.ToZone == ZoneType.Battlefield) asEntered = Snapshot(t, land);
        });
        var second = t.Alice.Zones.Hand.GetCards().First(c => c.Name == "Wastes" && c.InstanceId != land.InstanceId);
        bool? playable = null, castable = null, secondPlayable = null;
        var step = 0;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            switch (step++)
            {
                case 0:
                    if (selfGranted.Length != 0)
                    {
                        var hand = t.Facade.GetStateFor(t.Alice.Id)!.Players.Single(p => p.Id == t.Alice.Id).Hand;
                        Matches(hand.Cards.Single(c => c.InstanceId == land.InstanceId), printed, stackX: null, where: "in hand");
                    }
                    playable = p.LegalActions?.PlayableLandIds?.Contains(land.InstanceId) == true;
                    castable = p.LegalActions?.CastableCardIds?.Contains(land.InstanceId) == true;
                    return new PlayLandCommand(land.InstanceId);
                case 1:
                    secondPlayable = p.LegalActions?.PlayableLandIds?.Contains(second.InstanceId) == true;
                    return new PlayLandCommand(second.InstanceId);
                default:
                    return null;
            }
        }, maxTurns: 1);

        playable.Should().BeTrue($"{printed.Name} is played as a land (CR 305.1)");
        castable.Should().BeFalse($"{printed.Name} is a land: it is never cast (CR 305.9)");
        secondPlayable.Should().BeFalse("only one land is played each turn (CR 305.2)");
        second.Zone.Should().Be(ZoneType.Hand, "the second land play is refused");
        t.Problems.Where(p => !p.Contains("PlayLandCommand rejected", StringComparison.Ordinal)).Should().BeEmpty();

        if (sacrificesOnDecline)
            land.Zone.Should().Be(ZoneType.Graveyard, $"{printed.Name} is sacrificed after declining its entry price (CR 701.21a)");
        else if (!HasDepartureTrigger(face, land.Zone))
            land.Zone.Should().Be(ZoneType.Battlefield, $"{printed.Name} entered the battlefield");
        asEntered.Should().NotBeNull($"{printed.Name} entered before any departure");
        var snap = land.Zone == ZoneType.Battlefield ? Snapshot(t, land) : asEntered!;
        var inPlay = printed with { Subtypes = [.. printed.Subtypes.Union(selfGranted)] };
        Matches(snap, inPlay, stackX: null, where: "on the battlefield");
        foreach (var (type, colour) in BasicLandMana)
            if (inPlay.Subtypes.Contains(type))
                snap.ProducedManaColors.Should().Contain(colour, $"{printed.Name} is a {type}: it has \"{{T}}: Add {{{colour}}}\" (CR 305.6)");
    }

    private static readonly (string Type, string Colour)[] BasicLandMana =
    {
        ("Plains", "W"), ("Island", "U"), ("Swamp", "B"), ("Mountain", "R"), ("Forest", "G"),
    };

    // ── legendary ───────────────────────────────────────────────────────

    private static async Task LegendRuleLeavesOne(Printed printed)
    {
        // CR 704.5f. A size that counts lands needs one, or both die before the legend rule is asked.
        var oracle = Repo.GetByName(printed.Name)?.OracleText;
        var countsControlledLands = oracle?.Contains("the number of lands you control", StringComparison.Ordinal) == true
            || oracle?.Contains("the number of differently named lands you control", StringComparison.Ordinal) == true;
        string[] counted = countsControlledLands
            || printed.Name is "Braulios of Pheres Band" or "Dakkon Blackblade" or "Molimo, Maro-Sorcerer" ? ["Forest"] : [];
        // CR 704.5f, j: the initial battlefield skips entry. Give a printed 0/0 time to reach the legend rule.
        if (printed.Toughness == 0
            && NamedCardFactory.DeclaredDefinitionOf(printed.Name)?.Faces[0].Abilities.OfType<OwnEntryCountersDef>().Any() == true)
            counted = [.. counted, "Glorious Anthem"];
        // One that counts its caster's hand needs a card there.
        string[] held = printed.Name is "Soramaro, First to Dream" or "Psychosis Crawler" or "Tishana, Voice of Thunder" or "Masumaro, First to Live" ? ["Grizzly Bears"] : [];
        // CR 704.5m. Give the Auras bearers with different names so the legend rule can choose between the Auras.
        string[] bearers = printed.Subtypes.Contains("Aura", StringComparer.Ordinal) ? ["Grizzly Bears", "Craw Wurm"] : [];
        var t = LiveTable.Create(new Seat(Hand: held, Battlefield: [printed.Name, printed.Name, .. counted, .. bearers],
            Graveyard: GraveyardForCountedSize(printed.Name)), new Seat());
        if (bearers.Length != 0)
        {
            var auras = t.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.Name == printed.Name);
            foreach (var (aura, bearer) in auras.Zip(bearers))
                aura.AttachTo((Permanent)t.In(t.Alice, ZoneType.Battlefield, bearer));
        }
        AnswerRequiredAttacks(t);
        // "Up to two target creatures" on the one that dies would exile the one that stays: choose none (CR 115.6).
        t.TargetAnswer = p => p.TargetsView?.MinTargets == 0 ? new ChooseTargetsCommand(Array.Empty<Guid>()) : null;

        // CR 117.5, 704.5j: observe the result of the legend rule at priority, before a death trigger can remove
        // the remaining permanent or a later instruction can move the card which went to the graveyard.
        (int Kept, int Died)? afterRule = null;
        t.Observe = prompt =>
        {
            if (afterRule is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            afterRule = (t.Alice.Zones.Battlefield.CardsView.Count(c => c.Name == printed.Name),
                t.Alice.Zones.Graveyard.CardsView.Count(c => c.Name == printed.Name));
        };
        await t.RunAsync(_ => null, maxTurns: 1);

        t.Problems.Should().BeEmpty();
        afterRule.Should().Be((1, 1),
            $"two legendary {printed.Name} on one side: the legend rule puts one into the graveyard (CR 704.5j)");
    }

    // ── the game ────────────────────────────────────────────────────────

    private static bool NeedsCombatTarget(Printed printed) =>
        NeedsBlocker(printed)
        || NeedsUnblockedTarget(printed)
        || NamedCardFactory.DeclaredDefinitionOf(printed.Name)?.Faces[0].Spell?.Targets
            .Any(target => target.Description.StartsWith("target attacking ", StringComparison.Ordinal)) == true
        || Repo.GetByName(printed.Name)?.OracleText is { } text
            && (!printed.IsPermanent && text.Contains("damage to target attacking or blocking creature", StringComparison.Ordinal)
                || !printed.IsPermanent && CountDamageWords.Read(text) is
                    { Recipient: "target attacking creature" or "target attacking or blocking creature" }
                || RemovalTargetWords(printed.Name)?.Contains("attacking", StringComparison.Ordinal) == true
                || text.StartsWith("Target attacking creature gets ", StringComparison.Ordinal));

    private static bool NeedsBlocker(Printed printed) => NeedsOwnBlocker(printed) || RemovalTargetWords(printed.Name) is "target blocking creature" or "target blocked creature"
        || Repo.GetByName(printed.Name)?.OracleText?.StartsWith("Target blocking creature gets ", StringComparison.Ordinal) == true;

    private static bool NeedsUnblockedTarget(Printed printed) =>
        NamedCardFactory.DeclaredDefinitionOf(printed.Name)?.Faces[0].Spell?.Targets
            .Any(target => target.Description.StartsWith("target unblocked ", StringComparison.Ordinal)) == true;

    private static bool NeedsOwnBlocker(Printed printed) =>
        Repo.GetByName(printed.Name)?.OracleText?.StartsWith("Target blocking creature you control gets ", StringComparison.Ordinal) == true;

    /// <summary>The permanent target words of a spell that destroys, exiles or puts an object into its library.</summary>
    private static string? RemovalTargetWords(string name) =>
        NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Spell is
            { Effect: EffectDef.PutIntoLibrary, Targets: [{ Filter: ZoneSelector { Zone: ZoneType.Battlefield } } placement] }
            ? placement.Description
        : Repo.GetByName(name) is { } card
            ? PrintedLines.Of(card).Where(line => line.Number > 0)
                // A spell that removes and then does more (CR 608.2c) is aimed by its first sentence, which the family,
                // that reads whole paragraphs, does not read.
                .Select(line => FamilyRegistry.LineFamily("targeted-removal-spell").Read(card, line.RecordText)?.Parameters.Split(';')[1]
                    ?? (System.Text.RegularExpressions.Regex.Match(line.RecordText, @"^(?:Destroy|Exile) (target [^.]+)\. ") is
                        { Success: true } first ? first.Groups[1].Value : null))
                .FirstOrDefault(words => words is not null)
            : null;

    // One permanent for each kind of word such a spell names (#348809445): colours, types, a legend, a Human, a Spirit, a Wall,
    // a flier, a large and tapped creature. The engine picks among the legal ones.
    private static readonly string[] RemovalFixtures =
    [
        "Craw Wurm", "Air Elemental", "Walking Corpse", "Savannah Lions", "Youthful Knight", "Kami of Old Stone",
        "Wall of Stone", "Isamaru, Hound of Konda", "Nyxborn Marauder", "Mind Stone", "Glorious Anthem", "Wastes",
    ];

    private static bool AtCastStep(LiveTable table, Printed printed) =>
        NeedsBlocker(printed) || NeedsUnblockedTarget(printed) ? table.Facade.CurrentPhase == StepStateType.DeclareBlockers
        : NeedsCombatTarget(printed) ? table.Facade.CurrentPhase == StepStateType.DeclareAttackers : table.IsMain;

    private static readonly Dictionary<string, string> InTheCastersGraveyard = new(StringComparer.Ordinal)
    {
        ["Cantivore"] = "Pacifism",
        ["Cognivore"] = "Shock",
        ["Magnivore"] = "Divination",
        ["Melek, Reforged Researcher"] = "Opt",
        ["Mortivore"] = "Grizzly Bears",
        ["Revenant"] = "Grizzly Bears",
        ["Terravore"] = "Forest",
        ["Boneyard Wurm"] = "Grizzly Bears",
        ["Lord of Extinction"] = "Grizzly Bears",
        ["Slag Fiend"] = "Mind Stone",
        ["Splinterfright"] = "Grizzly Bears",
    };

    // CR 704.5f. A creature whose toughness counts cards in a graveyard needs one there.
    private static string[] GraveyardForCountedSize(string card) =>
        InTheCastersGraveyard.TryGetValue(card, out var counted) ? [counted] : [];

    // CR 613.4c. A card's own counted bonus is a printed line with its own proof, as a "*" is: line 0 shows a value.
    private static bool CountsItsOwnBonus(string name) => Repo.GetByName(name) is { } row
        && PrintedLines.Of(row).Any(line => FamilyRegistry.LineFamily("self-count-bonus").Read(row, line.RecordText) is not null);

    [System.Text.RegularExpressions.GeneratedRegex(
        @"\byour devotion to (white|blue|black|red|green)(?: and \w+)? is less than (five|seven)\b")]
    private static partial System.Text.RegularExpressions.Regex DevotionLine();

    // CR 700.5a. Leave enough mana symbols of the first named color to see the printed type line.
    private static IEnumerable<string> DevotionPermanents(string text)
    {
        var devotion = DevotionLine().Match(text);
        if (!devotion.Success) return [];
        var permanent = devotion.Groups[1].Value switch
        {
            "white" => "Savannah Lions",
            "blue" => "Merfolk of the Pearl Trident",
            "black" => "Diregraf Ghoul",
            "red" => "Goblin Piker",
            _ => "Grizzly Bears",
        };
        return Enumerable.Repeat(permanent, devotion.Groups[2].Value == "five" ? 5 : 7);
    }

    /// <summary>Alice has the card in hand and <paramref name="lands"/>; Bob
    /// has creatures for targets unless they would reduce the printed price
    /// under test, and an enchantment when the spell aims at one.</summary>
    private static LiveTable Table(Printed printed, IReadOnlyList<string> lands, params string[] bobAlso)
    {
        var card = Repo.GetByName(printed.Name);
        // An adventurer card's row has no text of its own: its faces have it.
        var text = card is { Layout: "adventure" } ? string.Join('\n', card.Faces.Select(f => f.OracleText)) : card?.OracleText ?? "";
        var shrinksEnchantedCreature = printed.Subtypes.Contains("Aura", StringComparer.Ordinal)
            && card is not null && (PrintedLines.Of(card).Any(line =>
                FamilyRegistry.LineFamily("static-bonus").Read(card, line) is { } bonus
                && StaticBonusFamily.PartitionOf(bonus) == StaticBonusFamily.AttachedLowersToughness)
                || NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Abilities.OfType<RuleEffects.StaticCombatRule>()
                    .Any(rule => rule.Affects is AttachedToSelector && rule.Characteristics.Any(part =>
                        part is LayerPart.PtModify { Delta.Toughness: Quantity.Constant { Value: < 0 } })) == true);
        var combat = NeedsCombatTarget(printed);
        // CR 704.5f. A creature whose size counts cards in a graveyard has one there; one that counts snow lands is paid
        // for with them, so no extra land changes what its price can be paid with.
        var counted = text.Contains("the number of other creature cards in your graveyard", StringComparison.Ordinal)
            ? new[] { "Grizzly Bears" } : GraveyardForCountedSize(printed.Name);
        if (printed.Name == "Drift of the Dead" && lands.Contains("Swamp")) lands = lands.Select(_ => "Snow-Covered Swamp").ToList();
        // A fight spell also needs a creature of its caster's (#4888, Prey Upon),
        // and an additional cost something to be paid with (CR 601.2f).
        var definition = NamedCardFactory.DeclaredDefinitionOf(printed.Name)?.Faces[0];
        var costs = definition?.Abilities
            .OfType<CastWayDef>().Where(way => way.From is null).SelectMany(way => way.Costs).ToArray() ?? [];
        var material = costs.Select(RequiredCastPaymentFixture.MaterialFor)
            .OfType<RequiredCastPaymentFixture.Material>().ToArray();
        IEnumerable<string> ForPrice(ZoneType zone) => material.Where(item => item.Origin == zone)
            .SelectMany(item => Enumerable.Repeat(item.Name, item.Count));
        var spare = costs.Length > 0 ? ForPrice(ZoneType.Hand) : Enumerable.Repeat("Wastes",
            Math.Max(ScenarioKit.RequiredDiscardCount(text),
                text.Contains("additional cost to cast this spell, discard a card", StringComparison.Ordinal) ? 1 : 0));
        // Equip reminder text does not make a target for a spell with Convoke (CR 702.51a).
        var rulesText = System.Text.RegularExpressions.Regex.Replace(text, @"\([^)]*\)", "");
        var fodder = rulesText.Contains("target creature you control", StringComparison.OrdinalIgnoreCase)
            || rulesText.Contains("target creature you own", StringComparison.OrdinalIgnoreCase)
            || definition?.Spell is { Effect: EffectDef.ReturnToOwnersHand } permanentReturn
                && permanentReturn.Targets.Any(t => t.Description.EndsWith("nonland permanent you control", StringComparison.Ordinal))
            || rulesText.Contains("Target artifact or creature you control", StringComparison.Ordinal)
            || costs.Length == 0 && text.Contains("additional cost to cast this spell, sacrifice an artifact or creature", StringComparison.Ordinal)
            || text.Contains("Enchant creature you control", StringComparison.Ordinal) || combat
            ? new[] { "Memnite" }
            : text.StartsWith("Two target creatures you control ", StringComparison.Ordinal) ? ["Memnite", "Memnite"] : [];
        var devotion = DevotionPermanents(text);
        // CR 205.4e: the price check for a legendary sorcery needs a legendary creature or planeswalker.
        string[] requiredLegend = printed.Types.Contains("Sorcery") && printed.Supertypes.Contains("Legendary")
            ? ["Isamaru, Hound of Konda"] : [];
        // A spell that destroys or exiles "target enchantment" has one to aim at (#5374).
        var enchantment = text.Contains("target enchantment", StringComparison.Ordinal) ? new[] { "Glorious Anthem" } : [];
        // A spell that destroys "target blue permanent" has one to aim at (#4374).
        var blue = text.Contains("target blue permanent", StringComparison.Ordinal) ? new[] { "Merfolk Looter" } : [];
        // A spell that exiles a creature, artifact or unrestricted card has one to aim at (CR 601.2c).
        // An Aura that enchants a creature card in a graveyard has one there (CR 303.4a).
        var graveyard = System.Text.RegularExpressions.Regex.IsMatch(text,
                @"\btarget (?:artifact |creature )?cards? from (?:a (?:single )?graveyard|graveyards)\b")
            || text.Contains("Enchant creature card in a graveyard", StringComparison.Ordinal) ? new[] { "Memnite" } : [];
        // CR 601.2f. A targetless spell that counts both battlefields needs
        // an empty creature board to exercise its unreduced printed price.
        var clearBoard = !text.Contains("target", StringComparison.OrdinalIgnoreCase)
            && text.Split('\n').Any(line => CostModifierFamily.ReadSpellReduction(line.Trim())?.Amount
                is CostZoneAmount { Scope: CostZoneScope.All, Zone: ZoneType.Battlefield });
        const string auraBearer = StaticBonusLinesInAGameTests.Host;
        // Mogg Squad is -1/-1 for each other creature, so it lives only on a board without them.
        string[] opposingCreatures = clearBoard || printed.Name == "Mogg Squad" ? [] : shrinksEnchantedCreature
            ? [auraBearer, "Hill Giant", "Memnite"] : ["Hill Giant", "Memnite"];
        if (rulesText.Contains("target creature with mana value X.", StringComparison.OrdinalIgnoreCase))
            opposingCreatures = [.. opposingCreatures, "Elite Vanguard"];
        // CR 601.2c: an exact count requires distinct objects in that slot.
        if (definition?.Spell is { Effect: EffectDef.ReturnToOwnersHand } countedReturn)
        {
            var required = countedReturn.Targets
                .Where(t => t.Description.EndsWith("target nonland permanents", StringComparison.Ordinal))
                .Select(t => t.Min).DefaultIfEmpty().Max();
            if (required > opposingCreatures.Length)
                opposingCreatures = [.. opposingCreatures, .. Enumerable.Repeat("Hill Giant", required - opposingCreatures.Length)];
        }
        var removal = RemovalTargetWords(printed.Name) is not null;
        // A spell that returns "target enchanted permanent" has one to aim at, as one that removes it does.
        var returnsEnchanted = text.Contains("Return target enchanted permanent", StringComparison.Ordinal);
        if (removal) enchantment = [];
        // A spell aimed at "target creature with flying", or at a white or blue one, has one to aim at.
        var flyer = text.Contains("target creature with flying", StringComparison.Ordinal)
            || text.Contains("target white or blue creature", StringComparison.Ordinal) ? new[] { "Air Elemental" } : [];
        var multicolored = text.Contains("target multicolored creature", StringComparison.OrdinalIgnoreCase)
            ? new[] { "Watchwolf" } : [];
        // One of the two creatures above is an artifact, so a second target is needed (CR 601.2c).
        var nonartifact = text.Contains("two target nonartifact creatures", StringComparison.OrdinalIgnoreCase)
            ? new[] { "Elite Vanguard" } : [];
        // A spell that returns a card from its caster's graveyard has one of each description there (CR 601.2c).
        var ownGraveyardTarget = NamedCardFactory.DeclaredDefinitionOf(printed.Name)?.Faces[0].Spell is
            { } returnSpell && returnSpell.Targets.Any(target =>
                target is { Filter: ZoneSelector { Zone: ZoneType.Graveyard } }
                && (target.Min > 0 || target.CountIsX)
                && target.Description.EndsWith(" from your graveyard", StringComparison.Ordinal));
        string[] own = ownGraveyardTarget || card is not null
            && FamilyRegistry.LineFamily(GraveyardReturnSpellFamily.FamilyName).LinesOf(card.Name).Any()
            ? ["Grizzly Bears", "Goblin Guide", "Watchwolf", "Mind Stone", "Divination", "Ant-Man, Scott Lang"] : [];
        if (own.Length > 0 && NamedCardFactory.DeclaredDefinitionOf(printed.Name)?.Faces[0].Abilities
            .OfType<CostModifierDef>().Any(price => price is
            { Operation: CostOperation.Reduce, Targets.Predicate.Filter: ZoneSelector { Zone: ZoneType.Graveyard } }) == true)
            own = ["Hill Giant"];
        // CR 704.5f. Broodstar is as large as its caster's artifacts.
        var counting = printed.Name == "Broodstar" ? new[] { "Ornithopter" }
            : text.Contains("the total mana value of other creatures you control", StringComparison.Ordinal)
                ? new[] { "Grizzly Bears" } : [];
        // CR 704.5f. Sturmgeist, Soramaro, Maro, Masumaro, Psychosis Crawler and Tishana are as large as their caster's hand.
        var held = printed.Name is "Sturmgeist" or "Soramaro, First to Dream" or "Psychosis Crawler"
                or "Tishana, Voice of Thunder" or "Masumaro, First to Live" or "Maro"
            || text.Contains("power and toughness are each equal to the number of cards in your hand", StringComparison.Ordinal)
            ? new[] { "Grizzly Bears" } : [];
        var answer = SpellItAnswers(printed);
        string[] abilitySource = AnswersAnActivation(printed) ? [CounterAbilityGame.PumpSource, "Mountain"] : [];
        string[] recentTarget = NeedsRecentTarget(printed) ? ["Memnite"] : [];
        string[] opposingHand = text.Contains("If an opponent has no cards in hand, this spell costs", StringComparison.Ordinal)
            ? ["Wastes"] : [];
        // A spell that removes "target Plains or Island" has one to aim at (CR 601.2c).
        var plains = text.Contains("target Plains or Island", StringComparison.Ordinal) ? new[] { "Plains" } : [];
        // CR 303.4a. An Aura that enchants one basic land type has such a land to aim at when its caster controls none.
        var enchantedLand = BasicLandMana.Select(land => land.Type)
            .Where(type => AuraEnchant.Clause(text) == type && !lands.Contains(type)).ToArray();
        // CR 205.4g, 601.2c: a spell with exactly X snow-land targets needs a snow land to cast at one.
        if (text.Contains("target snow land", StringComparison.Ordinal)) bobAlso = [.. bobAlso, "Snow-Covered Forest"];
        var t = LiveTable.Create(
            // The table finds a split card by its first half's name.
            new Seat(Hand: [printed.Faces?[0].Name ?? printed.Name, .. spare, .. answer is { } spell ? new[] { spell.Name } : [], .. held, .. recentTarget],
                Battlefield: [.. lands, .. SacrificeInstructionGame.FodderForEntry(printed.Name), .. fodder, .. devotion, .. requiredLegend, .. answer?.Lands ?? [], .. counting, .. ForPrice(ZoneType.Battlefield)],
                Graveyard: [.. counted, .. own, .. ForPrice(ZoneType.Graveyard)]),
            new Seat(Hand: opposingHand, Battlefield: [.. opposingCreatures, .. enchantment, .. blue, .. flyer, .. multicolored, .. nonartifact, .. plains, .. enchantedLand, .. removal ? RemovalFixtures : [], .. NeedsBlocker(printed) && !removal ? new[] { "Craw Wurm" } : [], .. removal && text.Contains("enchanted permanent", StringComparison.Ordinal) ? new[] { "Pacifism" } : [], .. returnsEnchanted ? new[] { "Pacifism", "Craw Wurm" } : [], .. abilitySource, .. bobAlso], Graveyard: graveyard));
        foreach (var permanent in t.Alice.Zones.Battlefield.CardsView.Where(p => p.Name == SacrificeInstructionGame.EntryFodder))
            t.PreferTargets.Add(permanent.InstanceId);
        // CR 704.5f. A creature with a life-total penalty needs to enter while the caster's life is low enough.
        if (text.Contains(" gets -X/-X, where X is your life total", StringComparison.Ordinal)) t.Alice.SetLifeTotal(9);
        // Bob's permanents stay as they are through Alice's first turn: tapped for the words that ask for it, else untapped.
        if (removal && RemovalTargetWords(printed.Name)!.Contains(" tapped ", StringComparison.Ordinal)
            || text.Contains("Return target tapped creature", StringComparison.Ordinal)
            || AuraEnchant.Clause(text) == "tapped creature")
            foreach (var creature in t.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.IsEffectivelyCreature()))
                creature.Tap();
        // "Enchanted permanent" (#348809445): one of Bob's creatures wears an Aura.
        if (removal && RemovalTargetWords(printed.Name)!.Contains("enchanted permanent", StringComparison.Ordinal) || returnsEnchanted)
            ((Permanent)t.In(t.Bob, ZoneType.Battlefield, "Pacifism"))
                .AttachTo((Permanent)t.In(t.Bob, ZoneType.Battlefield, "Craw Wurm"));
        t.PreferTargets.Add(t.Bob.Id);
        // CR 704.5f/m: a toughness-reducing Aura needs a bearer that survives so both zones are observed.
        if (shrinksEnchantedCreature && !clearBoard)
            t.PreferTargets.Add(t.In(t.Bob, ZoneType.Battlefield, auraBearer).InstanceId);
        if (combat)
        {
            var (attacking, defending, attackerName, blockerName) = NeedsOwnBlocker(printed)
                ? (t.Bob, t.Alice, "Craw Wurm", "Memnite")
                : (t.Alice, t.Bob, "Memnite", "Craw Wurm");
            var attacker = t.In(attacking, ZoneType.Battlefield, attackerName);
            t.AttackAnswer = p => p.PlayerId == attacking.Id
                ? new DeclareAttackersCommand([new AttackerDeclarationDto(attacker.InstanceId, defending.Id)]) : null;
            t.PreferTargets.Add(attacker.InstanceId);
            if (NeedsBlocker(printed))
            {
                var blocker = t.In(defending, ZoneType.Battlefield, blockerName);
                t.Blocks.Add((blocker.InstanceId, attacker.InstanceId));
                t.PreferTargets.Add(blocker.InstanceId);
            }
        }
        // Direct harmful entry choices toward a legal opposing creature so the characteristics
        // check can observe the source after its ability resolves (CR 603.3d, 704.5f).
        var putsCreatureIntoLibraryOnEntry = NamedCardFactory.DeclaredDefinitionOf(printed.Name)?.Faces[0].Abilities
            .OfType<TriggeredAbilityDef>().Any(frame => frame is
                { When: TriggerDef.EntersSelf, Effect: EffectDef.PutIntoLibrary, Targets: [{ Description: "target creature" }] }) == true;
        if (text.Contains("among any number of target creatures", StringComparison.Ordinal)
            || PutCountersOnTargetFamily.MayRead(text) && text.Contains(" -1/-1 counter", StringComparison.Ordinal)
            || text.Contains("target creature gets -", StringComparison.Ordinal) || text.Contains("have target creature get -", StringComparison.Ordinal)
            || opposingCreatures.Contains("Hill Giant")
                // "... damage equal to its power to target creature" is the same harm.
                && (putsCreatureIntoLibraryOnEntry || System.Text.RegularExpressions.Regex.IsMatch(text,
                    @" damage(?: equal to [^.,]+?)? to target creature")))
            t.PreferTargets.Add(t.Bob.Zones.Battlefield.GetCards().First(c => c.Name == "Hill Giant").InstanceId);
        if (graveyard.Length > 0) t.PreferTargets.Add(t.Bob.Zones.Graveyard.GetCards().First().InstanceId);
        // A Leyline is declined before the game (CR 103.6), to be cast from hand.
        if (text.Contains("in your opening hand, you may begin the game with", StringComparison.Ordinal))
            t.YesNoAnswer = false;
        if (answer is { DeclineCast: true }) t.YesNoAnswer = false;
        ArrangeModalTargets(t, printed.Faces?[0].Name ?? printed.Name);
        return t;
    }

    // Cast a free creature this turn so a recent-creature restriction has a legal target (CR 601.2c).
    private static bool NeedsRecentTarget(Printed printed) =>
        RemovalTargetWords(printed.Name) is { } target && EntryHistoryPhrase.HasRelativeClause(target);

    private static ICard? RecentTargetFixture(LiveTable table, Printed printed) =>
        NeedsRecentTarget(printed) ? table.In(table.Alice, ZoneType.Hand, "Memnite") : null;

    // A stock of target shapes for the line-zero game. Only put a card into play when a typed requirement needs it,
    // so a modal card with enough legal modes keeps the existing board and price (CR 601.2c, 700.2a).
    private static readonly string[] ModalTargetStock =
        ["Memnite", "Elite Vanguard", "Grizzly Bears", "Forest", "Glorious Anthem", "Jace Beleren",
            "A.I.M. Bot", "Agent Maria Hill", "Shock", "Divination"];

    private static void ArrangeModalTargets(LiveTable t, string name)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(name) is not { Faces: [{ Spell.Effect: EffectDef.Modal modal }] }) return;
        var source = t.In(t.Alice, ZoneType.Hand, name);
        using var gameScope = t.Facade.Game.EnterScope();
        var context = new GameContext(t.Alice, t.Facade.Seats, t.Alice, 1, StepStateType.PreCombatMain, t.Facade.LiveStack);
        var chooser = new TargetChooser(t.Alice, source, SourceIsSpell: true, X: 1);
        var scope = new LiveScope(null, t.Alice, t.Facade.Services.Effects);

        int Shortage(TargetSpec spec) => spec.Min - TargetEvaluator.Candidates(spec, context, chooser).Count;
        bool IsReady(ModeDef mode) => mode.Targets.All(spec => Shortage(spec) <= 0);
        foreach (var mode in modal.Modes)
        {
            if (modal.Modes.Count(IsReady) >= modal.Min) return;
            if (mode.Targets.Any(spec => Shortage(spec) > 0
                && spec.Filter is not ZoneSelector { Zone: ZoneType.Graveyard or ZoneType.Battlefield })) continue;
            foreach (var spec in mode.Targets)
            {
                if (Shortage(spec) is > 0 and var missing && spec.Filter is ZoneSelector zone)
                    AddTargets(spec, zone, missing);
            }
        }

        void AddTargets(TargetSpec spec, ZoneSelector zone, int missing)
        {
            foreach (var player in new[] { t.Bob, t.Alice })
            foreach (var fixture in ModalTargetStock)
            {
                var row = Repo.GetByName(fixture)!;
                var candidate = (Card)DeckCardShellBuilder.Build(row);
                candidate.SetOwner(player);
                candidate.SetController(player);
                if (!LiveDefinition.Matches(zone.Filter, scope, candidate)) continue;
                if (zone.Zone == ZoneType.Graveyard)
                {
                    StartingPosition.Put(t.Facade, player, candidate, zone.Zone);
                    if (!TargetEvaluator.IsCandidate(spec, candidate, context, chooser))
                    {
                        player.Zones.Graveyard.RemoveCard(candidate);
                        continue;
                    }
                }
                else
                {
                    if (!TargetEvaluator.Admits(spec, candidate, chooser)) continue;
                    StartingPosition.Put(t.Facade, player, candidate, zone.Zone);
                }
                for (var i = 1; i < missing; i++)
                    StartingPosition.Put(t.Facade, player, DeckCardShellBuilder.Build(row), zone.Zone);
                return;
            }
        }
    }

    private sealed record SpellAnswer(string Name, string[] Lands, ZoneType? Destination, bool DeclineCast = false);

    // Supply the single stack target of a spell or of its own enters ability (CR 601.2c, 603.3d).
    private static SpellAnswer? SpellItAnswers(Printed printed)
    {
        var text = Repo.GetByName(printed.Name)?.OracleText ?? "";
        var counterDestination = text.Contains(
            ". If that spell is countered this way, exile it instead of putting it into its owner's graveyard.",
            StringComparison.Ordinal) ? ZoneType.Exile : ZoneType.Graveyard;
        var face = NamedCardFactory.DefinitionOf(printed.Name)?.Faces[0];
        if (DeclaredStackTarget(face) is { } declaration)
        {
            var (spec, effect) = declaration;
            if (spec is { Min: 1, Max: 1, Filter: SpellOrPermanentSelector both })
                spec = spec with { Filter = new SpellSelector(both.Spell) };
            if (spec.Filter is StackObjectSelector stack)
            {
                if (!stack.Kinds.HasFlag(StackObjectKind.Spell)) return null;
                spec = spec with { Filter = new SpellSelector(ObjectFilter.Any) };
            }
            if (spec.Filter is SpellSelector && StackTargetPhrase.Print(spec) is { } words)
            {
                var (name, lands) = SampleSpell(words["target ".Length..]);
                if (effect is EffectDef.CounterThenCast cast)
                    return new SpellAnswer(name, lands, cast.Counter.Destination, DeclineCast: true);
                if (effect is EffectDef.ChangeColors) return new SpellAnswer(name, lands, null);
                var destination = effect.StackOperationsAt(0).HasFlag(StackTargetOperations.Return)
                    ? ZoneType.Hand : counterDestination;
                return new SpellAnswer(name, lands, destination);
            }
        }

        // An activated counter on a permanent does not need a stack target to cast the permanent itself (CR 601.2c).
        var castText = printed.IsPermanent
            ? string.Join('\n', text.Split('\n').Where(line => !line.Contains(": ", StringComparison.Ordinal)))
            : text;
        // What a spell only quotes is an ability it gives, which asks the spell for no target (CR 113.1a).
        return LegacySpellTarget(System.Text.RegularExpressions.Regex.Replace(castText, "\"[^\"]*\"", "")) is { } legacy
            ? new SpellAnswer(legacy.Name, legacy.Lands, counterDestination)
            : null;
    }

    // Every ability-only counter admitted by this reader accepts an activation (CR 602.2).
    private static bool AnswersAnActivation(Printed printed) =>
        DeclaredStackTarget(NamedCardFactory.DefinitionOf(printed.Name)?.Faces[0]) is
        { Target.Filter: StackObjectSelector { Kinds: StackObjectKind.Activated or StackObjectKind.Ability } };

    private static (TargetSpec Target, EffectDef Effect)? DeclaredStackTarget(FaceDef? face)
    {
        if (face?.Spell is { Targets: [var target] } spell) return (target, spell.Effect);
        if (face is { HasFlash: true })
            foreach (var trigger in face.Abilities.OfType<TriggeredAbilityDef>())
                if (trigger is { When: TriggerDef.EntersSelf, Targets: [var onEntry] }
                    && (trigger.Effect is EffectDef.CounterThenCast or EffectDef.CounterSpell
                        || trigger.Effect.StackOperationsAt(0).HasFlag(StackTargetOperations.Return)))
                    return (onEntry, trigger.Effect);
        return null;
    }

    /// <summary>Target fixtures for counter and copy effects that still use legacy routes (#4374).</summary>
    private static (string Name, string[] Lands)? LegacySpellTarget(string text)
    {
        // A spell that answers only instants or instants and sorceries (Dispel, Flare of Duplication) is
        // given an instant of another colour than its own, paid with a land of its own (#4374).
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"(Counter|Copy) target instant( or sorcery)? spell"))
            return SampleSpell("instant spell");
        var m = System.Text.RegularExpressions.Regex.Match(text,
            @"Counter target (?<noun>[^.;]*?spell(?: with mana value (?:\d+|X)(?: or less| or greater)?)?)");
        // A modal spell with a mode that needs no spell is cast with that mode (Pyroblast). One whose other mode
        // asks for what this board has not (a permanent of two colours), or with no other mode, needs the spell.
        if (!m.Success || text.StartsWith("Choose one", StringComparison.Ordinal)
            && !text.Contains("multicolored", StringComparison.Ordinal)
            && text.Split('\u2022', StringSplitOptions.TrimEntries).Skip(1)
                .Any(mode => !mode.StartsWith("Counter ", StringComparison.Ordinal))) return null;
        return SampleSpell(m.Groups["noun"].Value);
    }

    private static (string Name, string[] Lands) SampleSpell(string noun) =>
        // The proof announces 1 for X.
        noun.Contains("mana value X", StringComparison.Ordinal)
            ? Answers.First(answer => answer.Name == "Giant Growth")
            : Answers.First(answer => CounterSpellGame.Is(answer.Name, noun));

    // Costs of coloured pips alone: the card's own lands pay none of them.
    private static readonly (string Name, string[] Lands)[] Answers =
    [
        ("Lotus Petal", []), ("Memnite", []), ("Giant Growth", ["Forest"]), ("Kalonian Tusker", ["Forest", "Forest"]),
        ("Opt", ["Island"]), ("Watchwolf", ["Forest", "Plains"]), ("Chaplain's Blessing", ["Plains"]),
        ("Phyrexian Obliterator", ["Swamp", "Swamp", "Swamp", "Swamp"]),
    ];

    /// <summary>The stack entry put up before the card of the proof, if it needs a target.</summary>
    private sealed class Answered(ICard? spell, ZoneType? destination = ZoneType.Graveyard, Permanent? source = null)
    {
        private bool _sent;
        private bool _pumpResolved;
        private readonly int _powerBefore = source?.GetEffectivePower() ?? 0;

        /// <summary>How many objects are on the stack when the card is cast.</summary>
        public int StackBefore => spell is null && source is null ? 0 : 1;

        /// <summary>The cast of the first spell, once, with an empty stack.</summary>
        public GameCommand? Cast(LiveTable table)
        {
            if (spell is null || _sent || table.StackCount != 0) return null;
            _sent = true;
            return LiveTable.Cast(spell);
        }

        /// <summary>Bob supplies an activation without spending any of Alice's test mana.</summary>
        public GameCommand? Activate(LiveTable table, Printed printed, PromptDto prompt)
        {
            if (source is null || _sent || !table.AliceTurn || !AtCastStep(table, printed) || table.StackCount != 0)
                return null;
            var offer = prompt.LegalActions?.ActivatableAbilities?
                .SingleOrDefault(a => a.PermanentInstanceId == source.InstanceId && a.Kind == "Activated");
            if (offer is null) return null;
            _sent = true;
            return new ActivateAbilityCommand(source.InstanceId, offer.AbilityId);
        }

        /// <summary>Prefer the entry chosen as the fixture before answering the cast's target prompt.</summary>
        public void PreferStackTarget(LiveTable table)
        {
            if (spell is null && source is null) return;
            var entry = table.Facade.GetStateFor(table.Alice.Id)!.Stack.Single(s => spell is not null
                ? s.Card?.InstanceId == spell.InstanceId
                : s.Kind == "ActivatedAbility" && s.SourceCardId == source!.InstanceId);
            table.PreferTargets.Insert(0, entry.Id);
        }

        // CR 700.2b, 603.3c: choose the counter mode while the spell the fixture supplied is still on the stack.
        public int? CounterMode(PromptDto prompt) => spell?.Zone == ZoneType.Stack
            ? prompt.ModeOptions?.FirstOrDefault(mode =>
                mode.IsChoosable && mode.Text.StartsWith("Counter target ", StringComparison.Ordinal))?.Index
            : null;

        // The pump wears off at cleanup. Observe its result when the next prompt gives a player priority.
        public void ObserveAbility() => _pumpResolved |= _sent && source is not null && source.GetEffectivePower() != _powerBefore;

        public void WasAnswered(LiveTable table, Printed printed)
        {
            if (source is not null)
            {
                source.Zone.Should().Be(ZoneType.Battlefield);
                _pumpResolved.Should().BeFalse($"{printed.Name} counters the pump without removing its source (CR 113.7a, 701.6a)");
            }
            if (spell is null || destination is not { } end) return;
            spell.Zone.Should().Be(end, $"{printed.Name} sends {spell.Name} to {destination} (CR 400.3, 701.6a, 608.2n)");
            table.Alice.Zones.GetZone(end).GetCards().Should().Contain(spell,
                $"{printed.Name} sends {spell.Name} to its owner's {destination}");
        }
    }

    private static Answered SpellToAnswer(LiveTable t, Printed printed) =>
        SpellItAnswers(printed) is { } answer
            ? new Answered(t.In(t.Alice, ZoneType.Hand, answer.Name), answer.Destination)
            : AnswersAnActivation(printed)
            ? new Answered(null, source: (Permanent)t.In(t.Bob, ZoneType.Battlefield, CounterAbilityGame.PumpSource))
            : new Answered(null);

    private static CardSnapshotDto Snapshot(LiveTable t, ICard card)
    {
        return t.Facade.GetStateFor(t.Alice.Id)!.Players.SelectMany(p => p.Battlefield.Cards)
            .Single(c => c.InstanceId == card.InstanceId);
    }

    /// <summary>Lands that pay the card's price here, with X = 1.</summary>
    private static List<string> PayingLands(Printed printed)
    {
        var lands = KeywordLines.LandsFor(printed.ManaCost, x: 1).ToList();
        var oracle = Repo.GetByName(printed.Name)?.OracleText ?? "";
        // This game casts in its own turn. Remove the printed generic and colored savings (CR 118.7).
        const string ownTurn = "During your turn, this spell costs ";
        if (oracle.StartsWith(ownTurn, StringComparison.Ordinal)
            && oracle.IndexOf(" less to cast.", ownTurn.Length, StringComparison.Ordinal) is var end && end >= 0)
            foreach (var saving in KeywordLines.LandsFor(oracle[ownTurn.Length..end], x: 1))
                if (!lands.Remove(saving) && saving != "Wastes") lands.Remove("Wastes");
        // CR 305.6, 601.2f. For a domain reducer, fund its printed cost with
        // lands that have no basic land types so the test sees the printed price.
        return oracle.Contains("less to cast for each basic land type among lands you control.", StringComparison.Ordinal)
            ? lands.Select(land => NotTheBasic.GetValueOrDefault(land, land)).ToList()
            : lands;
    }

    /// <summary>The basic lands that stand for a printed alternative cost ("sacrifice two Mountains",
    /// "return an Island", "if you control a Swamp"), as lands of the same colour that are no basic
    /// type. A card with such an alternative cost is refused one mana short only when its lands cannot
    /// pay it either (#4910, CR 118.9, 601.2f).</summary>
    private static readonly Dictionary<string, string> NotTheBasic = new()
    {
        ["Plains"] = "Adarkar Wastes", ["Island"] = "Adarkar Wastes", ["Swamp"] = "Underground River",
        ["Mountain"] = "Sulfurous Springs", ["Forest"] = "Brushland",
    };

    private static List<string> WithoutAlternative(Printed printed, List<string> lands) =>
        (Repo.GetByName(printed.Name)?.OracleText ?? "").Contains("rather than pay this spell's mana cost", StringComparison.Ordinal)
            // Wastes is a basic land too ("return a basic land").
            ? lands.Select(l => l == "Wastes" ? "Mutavault" : NotTheBasic.GetValueOrDefault(l, l)).ToList()
            : lands;

    // CR 601.2f. What the card's own line takes off on this table: one opponent (CR 702.125a), Broodstar's one
    // artifact, and the artifact creature that fights for a card that needs a creature in combat (Lens Flare). Its price
    // one mana short is one below that.
    private static int LoweredHere(Printed printed, IReadOnlyList<string> lands)
    {
        var oracle = Repo.GetByName(printed.Name)?.OracleText ?? "";
        if (oracle.Contains("less to cast, where X is the number of differently named lands you control", StringComparison.Ordinal))
            return lands.Distinct(StringComparer.Ordinal).Count();
        return printed.Name == "Broodstar"
            || oracle.Split('\n').Any(line => line.StartsWith("Undaunted", StringComparison.Ordinal)
                || line.StartsWith("Affinity for artifacts", StringComparison.Ordinal) && NeedsCombatTarget(printed))
            ? 1 : 0;
    }

    private static List<string> OneShort(Printed printed)
    {
        var lands = PayingLands(printed);
        var shortage = 1 + LoweredHere(printed, lands);
        for (var removed = 0; removed < shortage && lands.Count > 0; removed++)
        {
            var generic = lands.LastIndexOf("Wastes");
            lands.RemoveAt(generic >= 0 ? generic : lands.Count - 1);
        }
        return lands;
    }

    /// <summary>The same number of lands with one snow source replaced by an Island
    /// or one coloured pip funded by a Wastes.</summary>
    private static List<string>? WrongMana(Printed printed)
    {
        var lands = PayingLands(printed);
        var snow = lands.IndexOf(KeywordLines.SnowLand);
        if (snow >= 0)
        {
            lands[snow] = "Island";
            return lands;
        }
        var coloured = lands.FindIndex(l => l != "Wastes");
        if (coloured < 0) return null;
        lands[coloured] = "Wastes";
        return lands;
    }

    // ── printed vs observed ─────────────────────────────────────────────

    // CR 611.3a, 613.4b–c: a printed static ability can set or modify its own source.
    private readonly record struct CastBoard((int You, int Opponent) Hands, bool HasUntappedLand, bool OpponentHasWhiteOrBlueCreature,
        bool YourTurn);

    private readonly record struct OwnForm(ConditionalSelfStaticFamily.BaseForm? Base, int PowerBonus, int ToughnessBonus);

    private static CastBoard Board(LiveTable table) => new(
        (table.Alice.Zones.Hand.Count, table.Bob.Zones.Hand.Count),
        table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Any(card => card.IsPresentOnBattlefield && !card.IsTapped
            && table.Facade.ContinuousEffects.EffectiveTypes(card).Contains(CardType.Land)),
        table.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Any(card => card.IsPresentOnBattlefield
            && card.IsEffectivelyCreature() && card.GetEffectiveColors().Any(color => color is ManaColor.White or ManaColor.Blue)),
        table.AliceTurn);

    private static OwnForm OwnStatic(Printed printed, bool tapped, CastBoard board,
        bool entryTriggersResolved = false)
    {
        if (!printed.Types.Contains("Creature") || Repo.GetByName(printed.Name) is not { } row) return default;
        var family = new StaticBonusFamily();
        var conditional = new ConditionalSelfStaticFamily();
        var (power, toughness) = (0, 0);
        ConditionalSelfStaticFamily.BaseForm? baseForm = null;
        var lines = PrintedLines.Of(row);
        var investigated = entryTriggersResolved && lines.Any(line => line.Text is "When this creature enters, investigate."
            || line.Text == $"When {row.Name} enters, investigate.");
        foreach (var line in lines)
        {
            if (conditional.Read(row, line.Text) is { } conditionalReading
                && ConditionalSelfStaticFamily.Parse(conditionalReading.Parameters) is { } parts
                && ConditionalSelfStaticFamily.ReadCondition(parts.Condition, row) is { } condition
                && (HoldsOnCastingTurn(parts.Condition, condition, tapped, board)
                    || investigated && condition.AsFilter() is ObjectFilter.YouControlOne { Matching: ObjectFilter.IsAToken }))
            {
                if (parts.Change is { } bonus)
                {
                    power += bonus.Power;
                    toughness += bonus.Toughness;
                }
                if (parts.Becomes is { } form) baseForm = form;
            }
            if (family.Read(row, line.Text) is not { } reading || family.Define(reading) is not { } defined) continue;
            IEnumerable<AbilityDef> abilities = defined;
            if (abilities.Single() is AbilityDef.Static { Effect: { Affects: ZoneSelector group } effect }
                && Holds(group.Filter, printed, board.Hands)
                && effect.Parts.OfType<LayerPart.PtModify>().SingleOrDefault() is
                    { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } })
            {
                power += p.Value;
                toughness += t.Value;
            }
        }
        return new(baseForm, power, toughness);
    }

    // The cast fixture reads the creature outside combat, with an empty graveyard.
    private static bool HoldsOnCastingTurn(string words, ConditionDef condition, bool tapped, CastBoard board) => words switch
    {
        "you control no untapped lands" => !board.HasUntappedLand,
        "no opponent controls a white or blue creature" => !board.OpponentHasWhiteOrBlueCreature,
        _ => condition switch
        {
            ConditionDef.YourTurn => board.YourTurn,
            ConditionDef.StaticStatus { Status: StaticStatusKind.NeitherAttackingNorBlocking }
                or ConditionDef.GraveyardCount { Comparison: ConditionDef.CountComparison.None } => true,
            ConditionDef.SourceTapState state => state.Tapped == tapped,
            ConditionDef.PlayerCount count => HoldsForHands(count, board.Hands),
            _ => false,
        },
    };

    // Whether the card as printed, alone and on its caster's side, is in a group.
    private static bool Holds(ObjectFilter filter, Printed printed, (int You, int Opponent) hands) => filter switch
    {
        ObjectFilter.And(var a, var b) => Holds(a, printed, hands) && Holds(b, printed, hands),
        ObjectFilter.Or(var a, var b) => Holds(a, printed, hands) || Holds(b, printed, hands),
        ObjectFilter.Not(var a) => !Holds(a, printed, hands),
        ObjectFilter.SourceMatches(ObjectFilter.PlayerCount { Condition: var count }) => HoldsForHands(count, hands),
        ObjectFilter.ControlledByYou => true,
        ObjectFilter.ControlledByAnOpponent => false,
        ObjectFilter.HasCardType { Type: var type } => printed.Types.Contains(type.ToString()),
        ObjectFilter.HasCardSupertype { Supertype: var supertype } => printed.Supertypes.Contains(supertype.ToString()),
        ObjectFilter.HasCardSubtype { Subtype: var subtype } => printed.Subtypes.Contains(SubtypeNames.Printed(subtype)),
        ObjectFilter.HasColor { Color: var colour } => printed.Colors.Contains(colour.ToString(), StringComparer.OrdinalIgnoreCase)
            || printed.Colors.Contains(colour.ToString()[..1], StringComparer.OrdinalIgnoreCase),
        _ => false,
    };

    private static bool HoldsForHands(ConditionDef.PlayerCount count, (int You, int Opponent) hands) =>
        count.Measure == ConditionDef.CountMeasure.Hand && (count.Who switch
        {
            ConditionDef.CountSubject.You => count.Matches(hands.You),
            ConditionDef.CountSubject.AnOpponent => count.Matches(hands.Opponent),
            ConditionDef.CountSubject.EachPlayer => count.Matches(hands.You) && count.Matches(hands.Opponent),
            _ => false,
        });

    private static void Matches(CardSnapshotDto snap, Printed printed, int? stackX, string where, int counters = 0,
        (int Power, int Toughness)? setBase = null, OwnForm ownStatic = default)
    {
        var because = $"{printed.Name} {where} shows its printed characteristics (CR 109.3)";
        snap.Name.Should().Be(printed.Name, because);
        Normalise(snap.ManaCost).Should().Be(Normalise(printed.ManaCost), because);
        snap.ManaValue.Should().Be(printed.ManaValue + (stackX ?? 0) * printed.XSymbols,
            $"{because}; on the stack X counts as its value (CR 202.3e)");
        (snap.Colors ?? Array.Empty<string>()).Should().BeEquivalentTo(printed.Colors, because);
        (snap.Supertypes ?? Array.Empty<string>()).Should().BeEquivalentTo(printed.Supertypes, because);
        // CR 113.6 / 604.3 — "as long as ~ isn't on the battlefield, it's a P/T S creature
        // in addition to its other types" (Grist, #4171): outside the battlefield only.
        var off = printed.OffBattlefield is { } ob && !where.StartsWith("on the battlefield", StringComparison.Ordinal) ? ob : null;
        snap.Types.Should().BeEquivalentTo(printed.Types.Concat(off is null ? [] : ["Creature"]).Distinct(), because);
        // CR 205.1a. A form that supplies creature types replaces only the printed creature subtypes.
        var subtypes = ownStatic.Base is { Types.IsEmpty: false } form
            ? printed.Subtypes.Where(word => !SubtypeNames.TryParse(word, out var type) || !CreatureTypes.IsCreatureType(type))
                .Concat(form.Types.Select(SubtypeNames.Printed))
            : printed.Subtypes;
        (snap.Subtypes ?? Array.Empty<string>()).Should().BeEquivalentTo(subtypes.Concat(off?.Subtypes ?? []).Distinct(), because);
        if (off is not null)
        {
            snap.Power.Should().Be(off.Power, because);
            snap.Toughness.Should().Be(off.Toughness, because);
        }
        else if (where.StartsWith("on the battlefield", StringComparison.Ordinal) && !printed.Types.Contains("Creature"))
        {
            // CR 208.3, 301.7 — a noncreature permanent has no power or toughness, whatever it prints (a Vehicle).
            snap.Power.Should().BeNull(because);
            snap.Toughness.Should().BeNull(because);
        }
        else if (where != "on the stack" || !printed.Types.Contains("Creature"))
        {
            // CR 208.2a — a printed "*" is set by the card's own ability, which is a
            // printed line with its own proof: line 0 shows that a value is there.
            if (printed.StarPower || CountsItsOwnBonus(printed.Name)) snap.Power.Should().NotBeNull(because);
            else snap.Power.Should().Be((setBase?.Power ?? ownStatic.Base?.Power ?? printed.Power) + counters + ownStatic.PowerBonus,
                $"{because}, with its base change, counters and static bonus (CR 613.4b–c)");
            if (printed.StarToughness || CountsItsOwnBonus(printed.Name)) snap.Toughness.Should().NotBeNull(because);
            else snap.Toughness.Should().Be((setBase?.Toughness ?? ownStatic.Base?.Toughness ?? printed.Toughness) + counters + ownStatic.ToughnessBonus,
                $"{because}, with its base change, counters and static bonus (CR 613.4b–c)");
        }
        snap.Loyalty.Should().Be(printed.Loyalty, because);
    }

    private static string Normalise(string? cost) => (cost ?? "").Replace(" ", "");

    /// <summary>A card's printed characteristics, from the card data.</summary>
    private sealed record Printed(
        string Name, string ManaCost, int ManaValue, IReadOnlyList<string> Pips, int XSymbols,
        IReadOnlyList<string> Colors, IReadOnlyList<string> Supertypes, IReadOnlyList<string> Types,
        IReadOnlyList<string> Subtypes, int? Power, int? Toughness, int? Loyalty)
    {
        /// <summary>A split card's halves (CR 709.1); null for any other card.</summary>
        public IReadOnlyList<Printed>? Faces { get; init; }
        /// <summary>An adventurer card's inset (CR 716.2b, 721.2b), the spell it may be cast as; null for any other card.</summary>
        public Printed? Inset { get; init; }
        public bool IsFlip { get; init; }

        /// <summary>The printed power or toughness holds a "*" (CR 208.2a).</summary>
        public bool StarPower { get; init; }
        public bool StarToughness { get; init; }

        /// <summary>The creature body its own Oracle text gives it outside the battlefield; null for most cards.</summary>
        public OffBattlefieldBody? OffBattlefield { get; init; }

        private static readonly System.Text.RegularExpressions.Regex OffBattlefieldLine = new(
            @"[Aa]s long as [^,]+ isn't on the battlefield, it's an? (\d+)/(\d+) ([\w ]+) creature in addition to its other types",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        private static readonly HashSet<string> SupertypeWords = new(StringComparer.Ordinal) { "Legendary", "Basic", "Snow", "World", "Ongoing" };
        private static readonly Dictionary<string, string> ColourName = new()
        {
            ["W"] = "White", ["U"] = "Blue", ["B"] = "Black", ["R"] = "Red", ["G"] = "Green",
        };

        public bool IsPermanent => !Types.Contains("Instant") && !Types.Contains("Sorcery");

        public static Printed Of(CardEntity e)
        {
            // CR 710.2. Only the top half is a spell and enters with the unflipped characteristics.
            if (e.Layout == "flip" && e.Faces is [var top, _])
                return Face(top.Name, top.ManaCost ?? "", top.TypeLine ?? "", new CardEntity
                {
                    Cmc = e.Cmc,
                    Colors = top.Colors is { } colors ? JsonSerializer.Serialize(colors) : e.Colors,
                    OracleText = top.OracleText,
                    Power = top.Power,
                    Toughness = top.Toughness,
                    Loyalty = top.Loyalty,
                }) with { IsFlip = true };

            // CR 716.4, 721.4. In every zone but the stack an adventurer card has only its front's characteristics.
            if (e.Layout == "adventure" && e.Faces is [var main, var inset])
                return OfFace(main) with { Inset = OfFace(inset) };

            if (!e.Name.Contains(" // ", StringComparison.Ordinal))
                return Face(e.Name, e.ManaCost ?? "", e.TypeLine, e);

            var names = e.Name.Split(" // ");
            var costs = (e.ManaCost ?? "").Split(" // ");
            var typeLines = e.TypeLine.Split(" // ");
            var faces = names.Select((n, i) =>
            {
                var face = Face(n, costs[i], typeLines[i], e);
                // A half's colours and mana value are its own cost's (CR 105.2, 202.3, 709.3b).
                var colours = face.Pips.SelectMany(pip => pip.Split('/')).Where(ColourName.ContainsKey)
                    .Distinct().Select(c => ColourName[c]).ToList();
                return face with { Colors = colours, ManaValue = face.Pips.Sum(PipValue) };
            }).ToList();
            // In every zone but the stack, both halves combined (CR 709.4).
            return Face(e.Name, e.ManaCost ?? "", typeLines[0], e) with
            {
                Types = faces.SelectMany(f => f.Types).Distinct().ToList(),
                Subtypes = faces.SelectMany(f => f.Subtypes).Distinct().ToList(),
                Faces = faces,
            };
        }

        // The card data gives an adventurer card's colours for the front only, so a face's come from its own cost
        // and colour indicator (CR 105.2, 202.2, 204.1).
        private static Printed OfFace(CardEntityFace face)
        {
            var pips = System.Text.RegularExpressions.Regex.Matches(face.ManaCost ?? "", @"\{([^}]+)\}")
                .Select(m => m.Groups[1].Value).ToList();
            return Face(face.Name, face.ManaCost ?? "", face.TypeLine ?? "", new CardEntity
            {
                Cmc = pips.Sum(PipValue),
                Colors = JsonSerializer.Serialize(face.Colors ?? pips.SelectMany(pip => pip.Split('/')).Concat(face.ColorIndicator ?? [])
                    .Where(ColourName.ContainsKey).Distinct()),
                OracleText = face.OracleText,
                Power = face.Power,
                Toughness = face.Toughness,
                Loyalty = face.Loyalty,
            });
        }

        private static int PipValue(string pip) =>
            int.TryParse(pip, out var n) ? n : pip == "X" ? 0 : 1;

        private static Printed Face(string name, string manaCost, string typeLine, CardEntity e)
        {
            var halves = typeLine.Split('—', 2, StringSplitOptions.TrimEntries);
            var words = halves[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var subtypes = halves.Length > 1 ? CreatureTypes.Subtypes(halves[1]).ToArray() : Array.Empty<string>();
            var pips = System.Text.RegularExpressions.Regex.Matches(manaCost, @"\{([^}]+)\}").Select(m => m.Groups[1].Value).ToList();
            var colours = JsonSerializer.Deserialize<string[]>(e.Colors) ?? Array.Empty<string>();
            var offBody = e.OracleText is null ? null : OffBattlefieldLine.Match(e.OracleText);
            // CR 722.2c: a station card has no power or toughness off the battlefield.
            var hasBox = !Majik.Core.CardText.PrintedLines.IsStation(e.OracleText);
            // CR 702.73a, 604.3 — a card whose text makes it every creature type shows them all, in every zone.
            if (ChangelingFamily.Matches(e)) subtypes = [.. subtypes.Union(CreatureTypes.AllSubtypes.Select(SubtypeNames.Printed))];
            return new Printed(
                name, manaCost, e.Cmc ?? 0, pips, pips.Count(p => p == "X"),
                colours.Select(c => ColourName[c]).ToList(),
                words.Where(SupertypeWords.Contains).ToList(),
                words.Where(w => !SupertypeWords.Contains(w)).ToList(),
                subtypes,
                hasBox && int.TryParse(e.Power, out var p) ? p : null,
                hasBox && int.TryParse(e.Toughness, out var tough) ? tough : null,
                e.Loyalty)
            {
                StarPower = e.Power?.Contains('*') == true,
                StarToughness = e.Toughness?.Contains('*') == true,
                OffBattlefield = offBody is { Success: true }
                    ? new OffBattlefieldBody(int.Parse(offBody.Groups[1].Value), int.Parse(offBody.Groups[2].Value), offBody.Groups[3].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    : null,
            };
        }
    }

    private sealed record OffBattlefieldBody(int Power, int Toughness, IReadOnlyList<string> Subtypes);
}
