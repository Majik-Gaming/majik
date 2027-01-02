using FluentAssertions;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Targeting;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card games of <see cref="StaticGrantFamily"/>: every card with a definition whose line the family reads gives the
/// creature it is attached to (CR 301.5, 303.4), or a permanent of the group that you control the quoted trigger, which does what is printed for its controller, and no other
/// player's permanent has it. The card leaving takes the trigger away (CR 611.3a). The scenarios seat the same game with a
/// controller who does not own the card, at three seats, and with a token copy.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(StaticGrantFamily.FamilyName)]
public sealed partial class StaticGrantLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(StaticGrantFamily.FamilyName);

    /// <summary>A card built from its text alone has no static ability of this line, so it is neither played nor claimed.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, Variant.Plain));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryLine_GivesTheGroupItsQuotedTrigger(string name) => Play(name, Variant.Plain);

    /// <summary>An Aura that prints "Enchant creature" and one attached grant: its enchant line is proved here
    /// (<see cref="AttachedCombatRestrictionInAGameTests"/> claims it).</summary>
    internal static bool SelectsAura(CardEntity card)
    {
        if (!card.TypeLine.Contains("Aura", StringComparison.Ordinal)
            || NamedCardFactory.DeclaredDefinitionOf(card.Name) is null) return false;
        var printed = PrintedLines.Of(card);
        // Line 0, "Flash" or nothing, "Enchant creature" and the grant.
        return printed.Count >= 3 && (printed.Count == 3 || printed.Count == 4 && printed[1] is { Face: null, Text: "Flash" })
            && printed[^2] is { Face: null } enchant
            && new EnchantCreatureFamily().Read(card, enchant) is { Parameters: "creature" }
            && printed[^1] is { Face: null } grant && Family.Read(card, grant) is { } reading
            && StaticGrantFamily.PartitionOf(reading) is StaticGrantFamily.AttachedTrigger or StaticGrantFamily.AttachedActivation;
    }

    public static TheoryData<string, int> Auras()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue).Where(SelectsAura))
        {
            data.Add(card.Name, 2);
            data.Add(card.Name, 4);
        }
        return data;
    }

    // CR 303.4a, 702.5a: cast from hand, it can target a creature of either player and nothing else, and enters attached.
    [Theory]
    [MemberData(nameof(Auras))]
    public async Task TheAuraCastsOnACreatureAndEntersAttached(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var table = Table.Of(game);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var aura = (Permanent)game.Place(table.You, name, ZoneType.Hand);
        var mine = (Permanent)game.Place(table.You, "Metallic Sliver");
        var theirs = (Permanent)game.Place(table.Foe, "Metallic Sliver");
        game.Place(table.Foe, "Forest");
        KeywordLines.Give(game, table.You, KeywordLines.Mana(row.ManaCost));

        var targets = await KeywordLines.TargetsOffered(game, () => game.CastAsync(table.You, aura, theirs));
        targets.Should().BeEquivalentTo(new object[] { mine, theirs }, $"{name} enchants a creature");
        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Battlefield);
        aura.AttachedTo.Should().BeSameAs(theirs);
        Granted(theirs).Should().Be(1);
        Granted(mine).Should().Be(0);
    }

    internal static async Task Play(string name, Variant variant)
    {
        foreach (var line in Family.LinesOf(name))
        {
            var parts = StaticGrantFamily.Parse(line.Parameters)!;
            if (parts is { Subject: "Creatures you control", Quote: FirstTargetCounter })
            {
                await PlayFirstTargetCounter(name, variant, parts.Subject);
                continue;
            }
            if (QuotedLiveGrantGames.Plays(parts))
            {
                await QuotedLiveGrantGames.PlayCard(name, variant, parts);
                continue;
            }
            if (StaticGrantFamily.PartitionOf(line.Reading) == StaticGrantFamily.InstructionActivation)
            {
                await GrantedInstructionGames.PlayCard(name, variant, parts);
                continue;
            }
            if (StaticGrantFamily.IsAttached(parts.Subject))
            {
                await PlayAttached(name, variant, parts);
                continue;
            }
            var quote = parts.Quote;
            var yoursOnly = parts.Subject.EndsWith("you control", StringComparison.Ordinal);
            using var game = Table.New(variant);
            var table = Table.Of(game);
            for (var i = 0; i < 4; i++) game.Place(table.You, "Forest", ZoneType.Library);
            var mine = GroupBearer(game, table.You, parts.Subject);
            var theirs = GroupBearer(game, table.Foe, parts.Subject);
            const string goadOnEntry = "When this creature enters, goad target creature an opponent controls.";
            var goadTargets = quote == goadOnEntry
                ? new[] { TriggerEventGame.Creature(game, table.Foe), TriggerEventGame.Creature(game, table.Foe) } : [];
            if (quote == goadOnEntry)
                foreach (var target in goadTargets) game.Script(table.You).QueueTargets([target]);
            var card = table.Arrive(name);
            game.CheckStateBasedActions();

            mine.Abilities.OfType<ITriggeredAbility>().Should().ContainSingle($"{name}: the group has the trigger");
            theirs.Abilities.OfType<ITriggeredAbility>().Should().HaveCount(yoursOnly ? 0 : 1,
                $"{name}: another player's permanent has the trigger only when the group is not yours alone");

            if (quote == goadOnEntry)
            {
                await game.EnterAsync(table.You, "Metallic Sliver");
                await game.ResolveAsync();
                Assert.True(game.Game.IsGoadedBy(table.You, goadTargets[0]));
                Assert.False(game.Game.IsGoadedBy(table.You, goadTargets[1]));
                await game.EnterAsync(table.Foe, "Metallic Sliver");
                await game.ResolveAsync();
                Assert.False(game.Game.IsGoadedBy(table.You, goadTargets[1]));
                await game.EnterAsync(table.You, "Metallic Sliver");
                await game.ResolveAsync();
                Assert.True(game.Game.IsGoadedBy(table.You, goadTargets[1]));
            }
            else if (IsAttackFight(quote)) await AttacksAndFights(game, table.You, table.Foe, mine, card, name);
            else if (IsSelfTap(quote))
                (await Fire(game, table, mine, quote)).Should().Be(Expected(parts), $"{name}: the quoted trigger does what is printed");
            else if (IsEntryExile(quote)) await EntersAndExiles(game, table.You, table.Foe, mine, card, name, parts.Subject);
            else if (quote == DamageReceivedSelfEventGame.Head + ", it deals that much damage to target player or planeswalker.")
                await DealsDamageTaken(game, table, mine);
            else if (EntryDamageAndLife().Match(quote) is { Success: true } damage)
                await EntersAndDealsDamage(game, table, name, card, parts.Subject, damage);
            else if (quote.StartsWith("Whenever this creature attacks, ", StringComparison.Ordinal))
                await AttacksAndDoesAsPrinted(game, table.You, table.Foe, mine, quote);
            else if (IsBlockedQuote(quote))
                Assert.Equal((2, 2, 2), await ResolveBlockedQuote(game, table.You, table.Foe, mine));
            else await ConnectsAndDoesAsPrinted(game, table.You, table.Foe, mine, quote, name);

            if (card.IsPresentOnBattlefield) game.Leave(card, ZoneType.Graveyard);
            game.CheckStateBasedActions();
            mine.Abilities.OfType<ITriggeredAbility>().Should().BeEmpty($"{name}: the grant ends with its source (CR 611.3a)");
        }
    }

    private const string FirstTargetCounter =
        SelfBecomesTargetEventGame.Either + ", counter that spell or ability.";

    // CR 109.5, 400.7, 603.2. Each creature remembers its own first targeting event for the turn.
    private static async Task PlayFirstTargetCounter(string name, Variant variant, string subject)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var you = table.You;
        var opponent = game.Players.Last(player => player != you);
        var first = GroupBearer(game, you, subject);
        var second = GroupBearer(game, you, subject);
        var theirs = GroupBearer(game, opponent, subject);
        var source = table.Arrive(name);
        var countered = game.Record<SpellCounteredEvent>();

        await Aim(you, first, expected: true);
        await Aim(opponent, first, expected: false);
        await Aim(opponent, second, expected: true);
        await Aim(you, theirs, expected: false);
        if (source.IsEffectivelyCreature()) await Aim(opponent, source, expected: true);

        game.Leave(first, ZoneType.Exile);
        game.MoveOntoBattlefield(you, first);
        await Aim(opponent, first, expected: true);

        game.SetTurn(opponent, turn: 2);
        var manipulator = (Permanent)game.Place(opponent, "Icy Manipulator");
        game.AddMana(opponent, "2");
        var tap = Assert.Single(manipulator.Abilities.OfType<IActivatedAbility>());
        Assert.True(await game.ActivateAsync(opponent, tap, second));
        await game.ResolveAsync();
        Assert.False(second.IsTapped);
        manipulator.Untap();
        Assert.True(await game.ActivateAsync(opponent, tap, second));
        await game.ResolveAsync();
        Assert.True(second.IsTapped);

        async Task Aim(Player actor, Permanent target, bool expected)
        {
            var spell = SelfBecomesTargetEventGame.Hold(game, actor, targetSpec: TargetSpec.Permanent());
            Assert.True(await game.CastAsync(actor, spell, target));
            await game.ResolveAsync();
            Assert.Equal(expected, countered.Any(eventData => eventData.CounteredSpell.Card == spell));
        }
    }

    private static async Task DealsDamageTaken(TestGame game, Table table, Permanent bearer)
    {
        var dealer = game.Place(table.Foe, "Hill Giant");
        var walker = (Permanent)game.Place(table.Foe, "Chandra Nalaar");
        walker.Counters.Add(CounterType.Loyalty, 6);
        var life = table.Foe.LifeTotal;
        var damage = game.Record<DamageDealtEvent>();
        bearer.Counters.Add(CounterType.PlusOnePlusOne, 2);
        game.Services.Replacements.Register(new FiniteDamageShield(bearer, 1));
        game.Script(table.You).QueueTargetChoice(request =>
        {
            Assert.Contains(table.Foe, request.LegalCandidates);
            Assert.Contains(walker, request.LegalCandidates);
            Assert.DoesNotContain(dealer, request.LegalCandidates);
            Assert.DoesNotContain(bearer, request.LegalCandidates);
            return [table.Foe];
        });

        // CR 120.4b: prevention reduces the amount that is actually dealt.
        DamageFunnel.Deal(bearer, 3, dealer, events: game.Services.EventBus);
        await game.ResolveAsync();

        var hit = Assert.Single(damage, entry => ReferenceEquals(entry.SourceCard, bearer));
        Assert.Same(table.Foe, hit.TargetPlayer);
        Assert.Equal(2, hit.Amount);
        Assert.Equal(life - 2, table.Foe.LifeTotal);
    }

    internal static Permanent GroupBearer(TestGame game, Player controller, string subject)
    {
        if (!subject.Contains("blue creatures", StringComparison.Ordinal))
            return (Permanent)game.Place(controller, "Metallic Sliver");
        var blueSliver = CardDefinition.Creature("Fixture Blue Sliver", "{U}", 1, 1)
            .WithType(CardType.Artifact).WithSubtype(CardSubtype.Sliver).Build();
        return (Permanent)game.Place(controller, (Card)DefinitionBuild.Build(blueSliver, controller));
    }

    // CR 301.5, 303.4, 611.3a: nothing until the card is attached; then only the creature it is on has the printed change,
    // keywords and one quoted trigger. An Equipment moves to another creature through its equip ability and the grant moves
    // with it (CR 301.5c). The card leaving takes all of it away.
    private static async Task PlayAttached(string name, Variant variant, StaticGrantFamily.Parts parts)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        for (var i = 0; i < 6; i++) game.Place(table.You, "Forest", ZoneType.Library);
        var first = (Permanent)game.Place(table.You, "Metallic Sliver");
        var second = (Permanent)game.Place(table.You, "Metallic Sliver");
        var theirs = (Permanent)game.Place(table.Foe, "Metallic Sliver");
        var equipment = parts.Subject.StartsWith("Equipped", StringComparison.Ordinal);
        Permanent card;
        if (equipment)
        {
            card = table.Arrive(name);
            await game.ResolveAsync();
        }
        else
        {
            var aura = (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, table.Owner, auraEntry: AuraEntry.AttachedTo(first));
            if (table.Variant == Variant.Copy)
            {
                var token = TokenFactory.CreateCopies(aura, table.You, 1, game.Services.Zones, auraEntry: AuraEntry.AttachedTo(first)).Single();
                ScenarioKit.Leave(game, aura);
                aura = token;
            }
            else if (table.Variant == Variant.ControlChange) aura.ChangeController(table.You);
            card = aura;
            // An Aura can trigger on entry and grant a trigger at the same time (CR 603.6a, 611.3b).
            await game.ResolveAsync();
            game.Services.Effects.ExpireEndOfTurn();
        }
        game.CheckStateBasedActions();
        card.Controller.Should().BeSameAs(table.You);
        if (equipment)
        {
            Expect(first, parts, false, $"{name}: nothing is equipped yet (CR 301.5)");
            await EquippedCreatureGetsLinesInAGameTests.Attach(game, table, card, first);
        }
        Expect(first, parts, true, $"{name}: the attached creature has the line");
        Expect(second, parts, false, $"{name}: only the attached creature");
        Expect(theirs, parts, false, $"{name}: only the attached creature");

        var host = first;
        if (equipment)
        {
            await EquippedCreatureGetsLinesInAGameTests.Attach(game, table, card, second);
            Expect(first, parts, false, $"{name}: the grant leaves the old host (CR 301.5c)");
            Expect(second, parts, true, $"{name}: and the new host has it");
            host = second;
        }

        var nonlands = table.You.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => !card.HasType(CardType.Land));
        if (PowerTokenQuote(parts.Quote) is { } tokenQuote)
            await ActivatePowerTokenQuote(game, table, host, tokenQuote);
        else
            (await Fire(game, table, host, parts.Quote)).Should().Be(Expected(parts, nonlands), $"{name}: the quoted trigger does what is printed");

        if (host.Zone == ZoneType.Battlefield)
        {
            ScenarioKit.Leave(game, card);
            // Effects from an already resolved trigger last through their own duration (CR 611.2a, 514.2).
            game.Services.Effects.ExpireEndOfTurn();
            game.CheckStateBasedActions();
            Expect(host, parts, false, $"{name}: the grant ends with its source (CR 611.3a)");
        }
    }

    internal static void Expect(Permanent creature, StaticGrantFamily.Parts parts, bool has, string because)
    {
        var (power, toughness) = has ? parts.Change ?? (0, 0) : (0, 0);
        // A counter the granted trigger put there stays after the grant ends (CR 122.1a).
        var counters = Net(creature);
        StaticBonusProof.Stats(creature).Should().Be((1 + power + counters, 1 + toughness + counters), because);
        StaticBonusProof.Keywords(creature).Should().Equal(
            has ? parts.Keywords.Select(k => k.ToLowerInvariant()).Order(StringComparer.Ordinal) : [], because);
        Granted(creature).Should().Be(has ? 1 : 0, because);
    }

    /// <summary>The abilities <paramref name="creature"/>, which prints none, has been given: triggered or activated.</summary>
    internal static int Granted(Permanent creature) =>
        creature.Abilities.Count(ability => ability is ITriggeredAbility or ActivatedAbility);

    // +1/+1 counters less -1/-1 counters (CR 122.1a).
    private static int Net(Permanent creature) =>
        creature.Counters.Count(CounterType.PlusOnePlusOne) - creature.Counters.Count(CounterType.MinusOneMinusOne);

    private const int GrantedLifeGain = 3;

    private const string ThatManyCounters = "that many +1/+1 counters";

    private const string SelfTargetedHead = "Whenever this creature becomes the target of a spell, ";

    // The combat damage that makes a quote trigger: more than one where "that many" counts it, so that it is not mistaken for "a".
    private static int CombatDamage(string quote) => quote.Contains(ThatManyCounters, StringComparison.Ordinal) ? 2 : 1;

    /// <summary>What happened for the bearer's controller when the granted trigger resolved.</summary>
    internal sealed record Outcome(int Drawn, int Countered, int Life, int Exiled, string Token, bool Indestructible,
        int Pumped, string Looks, bool CreatureEntered, bool DrewAndPutLand = false, bool Unblockable = false,
        int LibraryToGraveyard = 0, int Discarded = 0, bool DamagedCreatureExiled = false, int Ventures = 0);

    /// <summary>What the printed quote says happens. A lifelink bearer also gains the damage that makes a combat damage
    /// trigger fire (CR 702.15b).</summary>
    internal static Outcome Expected(StaticGrantFamily.Parts parts, int nonlands = 0)
    {
        var quote = parts.Quote;
        bool Says(string words) => quote.Contains(words, StringComparison.Ordinal);
        if (!StaticGrantFamily.IsTriggerQuote(quote))
            return CopyOutcome("Metallic Sliver", haste: Says("except it has haste"), tapped: Says("{T}"),
                exiled: Says("Exile that token at the beginning of the next end step."));
        var hits = quote.StartsWith("Whenever this creature deals combat damage", StringComparison.Ordinal);
        var linked = parts.Keywords.Contains("lifelink") && hits;
        // CR 701.22, 701.25: surveil takes the cards from the library; scry is seen only by the action.
        var look = System.Text.RegularExpressions.Regex.Match(quote, @"\b(scry|surveil) (\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var surveilled = look.Success && look.Groups[1].Value.Equals("surveil", StringComparison.OrdinalIgnoreCase)
            ? int.Parse(look.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var token = Says("investigate") ? "Clue" : Says("Food token") ? "Food" : Says("Treasure token") ? "Treasure" : Says("Blood token") ? "Blood"
            : Says("Soldier creature token") ? "Soldier" : Says("Human creature token") ? "Human"
            : Says("Saproling creature token") ? "Saproling" : Says("Monster Role token") ? "Monster" : "";
        // The starting hand is empty. A loot or a connive draws the land on top and discards it.
        var loots = Says("draw a card, then discard a card") || Says("it connives.");
        var lands = Says(WhereXInstructionGame.DrawThenLand);
        var lifeGain = quote.StartsWith(LifeGainEventGame.Head + ",", StringComparison.Ordinal) ? GrantedLifeGain : 0;
        // CR 608.2h: "that many" is the damage just dealt or the life just gained.
        var counters = Says(ThatManyCounters) ? (hits ? CombatDamage(quote) : lifeGain) : Says("+1/+1 counter") ? 1 : Says("-1/-1 counter") ? -1 : 0;
        return new(lands || Says("draw a card") && token != "Clue" && !loots ? 1 : 0, counters,
            lifeGain + (Says("you gain 1 life") ? 1 : Says("you gain 2 life") ? 2 : 0) - (Says("lose 1 life") ? 1 : 0) + (linked ? CombatDamage(quote) : 0)
                // Aimed at "you" as the quote fires (CR 115.4).
                - (quote.StartsWith(SelfTargetedHead, StringComparison.Ordinal) && Says("deals 2 damage to any target") ? 2 : 0), Says("exile the top card") ? 1 : 0, token,
            Says("gains indestructible"), Says("number of nonland permanents you control") ? nonlands
                : Says("gets +1/+1 until end of turn") ? 1 : 0,
            look.Success ? look.Value.ToLowerInvariant() : "", IsPrivateCreatureLook(quote),
            DrewAndPutLand: lands, Unblockable: Says(SelfAttackWithAnotherBearerEventGame.Effect),
            LibraryToGraveyard: loots ? 1 : surveilled, Discarded: loots ? 1 : 0,
            DamagedCreatureExiled: Says(ExileThatCreatureInstructionGame.Instruction),
            Ventures: Says("venture into the dungeon") ? 1 : 0);
    }

    private static TriggeredCreatureToken? PowerTokenQuote(string quote)
    {
        const string head = "{T}: Create X ";
        const string tail = ", where X is this creature's power. Exile them at the beginning of the next end step.";
        if (!quote.StartsWith(head, StringComparison.Ordinal) || !quote.EndsWith(tail, StringComparison.Ordinal)) return null;
        return TriggeredCreatureToken.Read("create two " + quote[head.Length..^tail.Length]);
    }

    private static async Task ActivatePowerTokenQuote(TestGame game, Table table, Permanent bearer, TriggeredCreatureToken token)
    {
        game.SetTurn(table.Foe, StepStateType.PostCombatMain);
        bearer.ClearSummoningSickness();
        var ability = Assert.Single(bearer.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(table.You, ability));
        Assert.True(bearer.IsTapped);
        bearer.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var power = bearer.GetEffectivePower();
        var before = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();
        await game.ResolveAsync();

        var made = DeathTokenBatchEffectGame.Tokens(game).Where(entrant => !before.Contains(entrant)).ToArray();
        token.Compare(table.You, made, power);
        var moves = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.All(made, entrant => Assert.Contains(moves, move => move.Card == entrant && move.ToZone == ZoneType.Exile));
    }

    private static Outcome CopyOutcome(string copies, bool haste, bool tapped, bool exiled) =>
        new(0, 0, 0, 0, $"{copies}, haste {haste}, bearer tapped {tapped}, exiled at the next end step {exiled}", false, 0, "", false);

    // CR 602.2, 603.7, 707.2: the bearer's controller activates the quoted copy ability, and the next end step comes.
    private static async Task<Outcome> Activate(TestGame game, Table table, Permanent bearer)
    {
        // The next end step is the opponent's. "Your next end step" would leave the token here (CR 603.7b).
        var you = table.You;
        game.SetTurn(table.Foe, StepStateType.PostCombatMain);
        bearer.HasSummoningSickness = false;
        var had = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToHashSet();
        var ability = bearer.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        var tapped = bearer.IsTapped;
        await game.ResolveAsync();
        var made = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken && !had.Contains(p)).ToArray();
        var haste = made.All(token => token.HasEffectiveKeyword("haste"));
        // CR 704.5d. Sacrificed and exiled tokens both cease to exist. Observe the actual moves.
        var moves = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        return CopyOutcome(string.Join(',', made.Select(token => token.Name)), haste, tapped,
            made.All(token => moves.Any(move => move.Card == token && move.ToZone == ZoneType.Exile)));
    }

    // Makes the printed quote trigger on its bearer (or activates it) and resolves it.
    internal static async Task<Outcome> Fire(TestGame game, Table table, Permanent bearer, string quote)
    {
        var (you, foe) = (table.You, table.Foe);
        if (!StaticGrantFamily.IsTriggerQuote(quote)) return await Activate(game, table, bearer);
        var ventures = quote.Contains("venture into the dungeon", StringComparison.Ordinal)
            ? game.Record<VentureMarkerMovedEvent>() : null;
        if (ventures is not null) DungeonGameBoard.Arrange(game);
        var candidate = IsPrivateCreatureLook(quote) ? StockPrivateLook(game, you) : null;
        var land = StockOtherBearer(game, you, foe, quote);
        var library = you.Zones.Library.GetCards().ToArray();
        var discards = game.Record<DiscardedEvent>();
        var looks = new List<string>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(e =>
        {
            if (e.Action.ToLowerInvariant() is "scry" or "surveil")
                looks.Add($"{(e.Player == you ? "" : e.Player.Name + " ")}{e.Action.ToLowerInvariant()} {e.Amount}");
        });
        var (hand, life, counters) = (you.Zones.Hand.Count, you.LifeTotal, Net(bearer));
        var power = bearer.GetEffectivePower();
        var tokens = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToHashSet();
        var other = quote.Contains("target attacking creature", StringComparison.Ordinal)
            ? (Permanent)game.Place(you, "Metallic Sliver")
            : null;
        var namesDefender = quote.Contains("tap target creature defending player controls", StringComparison.Ordinal);
        var tapped = namesDefender || quote.Contains("tap target creature an opponent controls", StringComparison.Ordinal)
            ? (Permanent)game.Place(foe, "Metallic Sliver")
            : null;
        var otherDefenderCreature = namesDefender ? (Permanent)game.Place(foe, "Grizzly Bears") : null;
        bool Starts(string words) => quote.StartsWith(words, StringComparison.Ordinal);

        Permanent? damagedCreature = null;
        if (Starts("Whenever this creature deals combat damage, "))
        {
            damagedCreature = TriggerEventGame.Creature(game, foe);
            var before = game.Services.Triggers.PendingCount;
            DamageFunnel.Deal(damagedCreature, 1, bearer, events: game.Services.EventBus);
            game.Services.Triggers.PendingCount.Should().Be(before, "noncombat damage does not trigger the grant (CR 510.2)");
            DamageFunnel.Deal(damagedCreature, CombatDamage(quote), bearer, combat: true, events: game.Services.EventBus);
        }
        else if (Starts("Whenever this creature deals combat damage to a creature, "))
        {
            damagedCreature = TriggerEventGame.Creature(game, foe);
            DamageFunnel.Deal(damagedCreature, CombatDamage(quote), bearer, combat: true, events: game.Services.EventBus);
        }
        else if (Starts("Whenever this creature deals combat damage"))
        {
            game.Script(you).QueueYesNo(true);
            DamageFunnel.Deal(foe, CombatDamage(quote), bearer, combat: true, events: game.Services.EventBus);
        }
        else if (Starts("Whenever this creature deals damage to an opponent, ")
            || Starts("Whenever this creature deals damage to a player, "))
        {
            game.Script(you).QueueYesNo(true);
            DamageFunnel.Deal(foe, 1, bearer, events: game.Services.EventBus);
        }
        else if (Starts("Whenever this creature attacks alone, "))
            await Declare(game, you, (bearer, foe));
        else if (Starts("Whenever this creature attacks"))
        {
            if (other is not null)
            {
                game.Script(you).QueueTargets([other]);
                LiveAttack.Declare(you, foe, bearer, other);
            }
            if (tapped is not null) game.Script(you).QueueTargets([tapped]);
            game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bearer, foe));
        }
        else if (Starts(SelfTargetedHead))
        {
            // CR 603.2: another player's spell aimed at the bearer.
            game.Script(you).QueueTargets([you]);
            var aimed = SelfBecomesTargetEventGame.Hold(game, foe, targetSpec: TargetSpec.Permanent());
            game.Script(foe).QueueNextTargets([bearer]);
            (await game.ActAsync(foe, new PriorityAction.CastSpell(aimed, []))).Should().BeTrue();
        }
        else if (Starts("Whenever a creature an opponent controls dies"))
            game.Leave((Permanent)game.Place(foe, "Metallic Sliver"), ZoneType.Graveyard);
        else if (Starts("Whenever another creature dies"))
            game.Leave((Permanent)game.Place(you, "Metallic Sliver"), ZoneType.Graveyard);
        else if (Starts("Whenever a creature you control enters"))
        {
            // CR 109.5: "you" is the bearer's controller, so another player's creature must not trigger it.
            game.Enter(foe, "Metallic Sliver");
            game.Services.Triggers.PendingCount.Should().Be(0, $"'{quote}' watches only its controller's creatures");
            game.Enter(you, "Metallic Sliver");
        }
        else if (Starts("When this creature dies")) game.Leave(bearer, ZoneType.Graveyard);
        else if (IsSelfTap(quote)) Fx.Tap(bearer, foe).Should().BeTrue();
        else if (Starts(LifeGainEventGame.Head + ","))
        {
            LifeGainEventGame.Gain(game, foe, 2);
            game.Services.Triggers.PendingCount.Should().Be(0, "the creature's ability sees only its controller's life gains");
            LifeGainEventGame.Gain(game, you, GrantedLifeGain);
        }
        else if (Starts("At the beginning of"))
        {
            game.SetTurn(you);
            await game.BeginStepAsync(quote.Contains("end step", StringComparison.Ordinal) ? StepStateType.End : StepStateType.Upkeep);
        }
        else throw new NotSupportedException($"A quote these games do not know: {quote}");
        await game.ResolveAsync();
        if (tapped is not null) tapped.IsTapped.Should().BeTrue($"'{quote}' taps its target (CR 701.26a)");
        if (otherDefenderCreature is not null)
            otherDefenderCreature.IsTapped.Should().BeFalse("only the chosen creature is tapped (CR 115.1d)");

        var made = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken && !tokens.Contains(p))
            .Select(p => p.Name.Replace(" Token", "", StringComparison.Ordinal).Split(' ')[^1]).ToArray();
        var landEntered = land is { IsPresentOnBattlefield: true, IsTapped: true };
        var drawn = you.Zones.Hand.Count - hand + (landEntered ? 1 : 0);
        var grown = Net(bearer) - counters;
        var pumped = bearer.Zone == ZoneType.Battlefield ? bearer.GetEffectivePower() - power - grown : 0;
        var entered = candidate?.Zone == ZoneType.Battlefield;
        if (ventures is not null) Assert.All(ventures, move => Assert.Same(you, move.Player));
        return new(drawn, grown, you.LifeTotal - life,
            library.Count(card => card.Zone == ZoneType.Exile), string.Join(',', made),
            other?.HasEffectiveKeyword("indestructible") ?? false, pumped,
            string.Join(',', looks), entered, landEntered,
            game.Services.Effects.HasRestriction(bearer, CombatRestriction.CannotBeBlocked),
            library.Count(card => card.Zone == ZoneType.Graveyard), discards.Count(discard => discard.Player == you),
            DamagedCreatureExiled: damagedCreature?.Zone == ZoneType.Exile, Ventures: ventures?.Count ?? 0);
    }

    private static Permanent? StockOtherBearer(TestGame game, Player you, Player foe, string quote)
    {
        var attachment = System.Text.RegularExpressions.Regex.Match(quote,
            @" with an? (?<type>\w+) attached to (?:them|it)[.,]");
        if (!attachment.Success) return null;
        var other = (Permanent)game.Place(you, "Metallic Sliver");
        var subtype = Enum.Parse<CardSubtype>(attachment.Groups["type"].Value);
        CountedDrawThenHandEntryInAGameTests.Attach(game, foe, other, subtype);

        if (!quote.Contains(WhereXInstructionGame.DrawThenLand, StringComparison.Ordinal)) return null;
        var land = (Permanent)game.Place(you, "Forest", ZoneType.Library);
        var library = you.Zones.Library;
        library.RemoveCard(land);
        library.InsertCardAt(0, land);
        game.Script(you).OtherDeclarativeChoice = request =>
            request is { Kind: ChoiceKind.PickN, Intent: BotIntent.CheatIntoPlay }
                ? [Assert.Single(request.Candidates.OfType<Permanent>(), card => ReferenceEquals(card, land))]
                : null;
        return land;
    }

    private static bool IsPrivateCreatureLook(string quote)
    {
        const string head = "Whenever this creature attacks, ";
        return quote.StartsWith(head, StringComparison.Ordinal)
            && LookForSubtypeCreaturePhrase.Read(SliceInfo.Sentence(quote[head.Length..^1])) is not null;
    }

    private static Card StockPrivateLook(TestGame game, Core.Players.Player you)
    {
        var library = you.Zones.Library;
        var card = game.Place(you, AttackLookForSubtypeCreatureInstructionGame.Witness, ZoneType.Library);
        library.RemoveCard(card);
        library.InsertCardAt(0, card);
        game.Script(you).QueueLibraryPick(options => options.Should().ContainSingle().Which);
        return card;
    }

    internal static bool IsAttackFight(string quote) =>
        quote.StartsWith("Whenever this creature attacks, you may have it fight ", StringComparison.Ordinal);

    internal static bool IsSelfTap(string quote) =>
        quote.StartsWith(BecomesTappedEventGame.Self + ", ", StringComparison.Ordinal);

    private static bool IsEntryExile(string quote) =>
        quote.StartsWith("When this creature enters, you may exile target creature an opponent controls until ", StringComparison.Ordinal)
        && quote.EndsWith(" leaves the battlefield.", StringComparison.Ordinal);

    [GeneratedRegex(@"^When this creature enters, it deals (\d+) damage to target player or planeswalker and you gain (\d+) life\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex EntryDamageAndLife();

    private static async Task EntersAndDealsDamage(TestGame game, Table table, string name, Permanent granter,
        string subject, Match words)
    {
        // CR 113.7, 603.2: each grant is a separate trigger of the entering creature.
        var damage = int.Parse(words.Groups[1].Value, CultureInfo.InvariantCulture);
        var life = int.Parse(words.Groups[2].Value, CultureInfo.InvariantCulture);
        var second = (Permanent)game.Place(table.You, name);
        var friendly = GroupBearer(game, table.You, subject);
        var opposing = GroupBearer(game, table.Foe, subject);
        var triggers = game.Services.Triggers;
        triggers.Withdraw(triggers.QueuedSince(0));
        game.Leave(friendly, ZoneType.Hand);
        game.Leave(opposing, ZoneType.Hand);
        game.MoveOntoBattlefield(table.Foe, opposing);
        Assert.Empty(triggers.QueuedSince(0));

        var before = table.You.LifeTotal;
        var foeBefore = table.Foe.LifeTotal;
        var walker = game.Place(table.Foe, new Planeswalker("Fixture planeswalker", "{6}", 6));
        var hits = game.Record<DamageDealtEvent>();
        game.Script(table.You).QueueTargets([table.Foe]);
        game.Script(table.You).QueueTargets([walker]);
        game.MoveOntoBattlefield(table.You, friendly);
        Assert.Equal(2, triggers.QueuedSince(0).Count());
        await game.ResolveAsync();
        Assert.Equal(foeBefore - damage, table.Foe.LifeTotal);
        Assert.Equal(6 - damage, walker.Loyalty);
        Assert.Equal(before + 2 * life, table.You.LifeTotal);
        Assert.Equal(2, hits.Count);
        Assert.All(hits, hit => Assert.Same(friendly, hit.SourceCard));
        game.Leave(second, ZoneType.Graveyard);
        Assert.Single(friendly.Abilities.OfType<ITriggeredAbility>());
        Assert.True(granter.IsPresentOnBattlefield);
    }

    // CR 201.5a, 610.3: the grant gives the duration to the entrant. Removing the granter ends the grant,
    // and the exiled card returns when the entrant itself leaves.
    private static async Task EntersAndExiles(TestGame game, Player you, Player foe, Permanent oldBearer,
        Permanent granter, string name, string subject)
    {
        var victim = game.Place(foe, "Grizzly Bears");
        var entrant = GroupBearer(game, you, subject);
        game.Leave(entrant, ZoneType.Hand);
        var triggers = game.Services.Triggers;
        triggers.Withdraw(triggers.QueuedSince(0));
        game.Script(you).QueueTargets([victim]);
        game.Script(you).QueueYesNo(true);
        game.MoveOntoBattlefield(you, entrant);
        await game.ResolveAsync();
        victim.Zone.Should().Be(ZoneType.Exile);

        game.Leave(granter, ZoneType.Graveyard);
        oldBearer.Abilities.OfType<ITriggeredAbility>().Should().BeEmpty($"{name}: the grant has ended");
        victim.Zone.Should().Be(ZoneType.Exile);
        game.Leave(entrant, ZoneType.Graveyard);
        victim.Zone.Should().Be(ZoneType.Battlefield);
        victim.Controller.Should().BeSameAs(foe);
    }

    // The bearer attacks, its controller takes the offer, and it and the granter deal each other damage (CR 701.14a).
    internal static async Task AttacksAndFights(TestGame game, Core.Players.Player you, Core.Players.Player foe,
        Permanent bearer, Permanent granter, string name)
    {
        var (dealt, taken) = (bearer.GetEffectivePower(), granter.GetEffectivePower());
        var damage = granter.MarkedDamage;
        game.Script(you).QueueYesNo(true);
        game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bearer, foe));
        await game.ResolveAsync();

        granter.MarkedDamage.Should().Be(damage + dealt, $"{name}: the bearer deals its power to the granter");
        taken.Should().BeGreaterThan(bearer.GetEffectiveToughness());
        bearer.Zone.Should().Be(ZoneType.Graveyard, $"{name}: the granter deals its power to the bearer");
    }

    // Combat damage to a player, then what the printed quote says happens for the bearer's controller.
    internal static async Task ConnectsAndDoesAsPrinted(TestGame game, Core.Players.Player you, Core.Players.Player foe,
        Permanent bearer, string quote, string name)
    {
        var paidToken = PaidArtifactToken().Match(quote);
        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToHashSet();
        if (paidToken.Success)
        {
            KeywordLines.Give(game, you, KeywordLines.Mana(paidToken.Groups[1].Value));
            game.Script(you).QueueYesNo(true);
        }
        var hand = you.Zones.Hand.Count;
        var library = you.Zones.Library.Count;
        var counters = bearer.Counters.Count(CounterType.PlusOnePlusOne);
        DamageFunnel.Deal(foe, 1, bearer, combat: true, events: game.Services.EventBus);
        await game.ResolveAsync();

        if (quote.EndsWith("draw a card.", StringComparison.Ordinal))
            (you.Zones.Hand.Count - hand).Should().Be(1, $"{name}: the bearer's controller draws");
        else if (quote.Contains("+1/+1 counter", StringComparison.Ordinal))
            bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters + 1, $"{name}: the bearer gets the counter");
        else if (quote.Contains("exile the top card of your library", StringComparison.Ordinal))
            (library - you.Zones.Library.Count).Should().Be(1, $"{name}: the top card is exiled");
        else if (paidToken.Success)
        {
            var token = you.Zones.Battlefield.CardsView.OfType<Creature>().Should()
                .ContainSingle(card => card.IsToken && !tokens.Contains(card)).Subject;
            token.Name.Should().Be(paidToken.Groups[2].Value + " Token");
            (token.BasePower, token.BaseToughness).Should().Be((1, 1));
            CurrentCharacteristics.HasType(token, CardType.Artifact).Should().BeTrue();
            CardColors.GetColors(token).Should().BeEmpty();
            you.ManaPool.IsEmpty.Should().BeTrue();
        }
        else throw new NotSupportedException($"{name}: a quote these games do not know: {quote}");
    }

    [GeneratedRegex(@"you may pay ((?:\{[^}]+\})+)\. If you do, create a 1/1 colorless (\w+) artifact creature token\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PaidArtifactToken();

    [GeneratedRegex(@"^Whenever this creature attacks, (?:it deals (\d+) damage to any target|each opponent loses (\d+) life and you gain (\d+) life)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex AttackLifeChange();

    private static async Task AttacksAndDoesAsPrinted(TestGame game, Player you, Player foe, Permanent bearer, string quote)
    {
        var reading = AttackLifeChange().Match(quote);
        reading.Success.Should().BeTrue($"the test supports the printed quote '{quote}'");
        var before = game.Players.Select(player => (Player: player, Life: player.LifeTotal)).ToArray();
        if (reading.Groups[1].Success) game.Script(you).QueueTargets([foe]);
        game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bearer, foe));
        await game.ResolveAsync();

        var targeted = reading.Groups[1].Success;
        var loss = int.Parse(reading.Groups[targeted ? 1 : 2].Value, CultureInfo.InvariantCulture);
        var gain = targeted ? 0 : int.Parse(reading.Groups[3].Value, CultureInfo.InvariantCulture);
        foreach (var (player, life) in before)
        {
            var change = player == you ? gain : !targeted || player == foe ? -loss : 0;
            player.LifeTotal.Should().Be(life + change);
        }
    }
}
