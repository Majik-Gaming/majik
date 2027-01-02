using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.NodePilot;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Adventures;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Put N +1/+1 counters on [a target, each of up to N targets, or each creature you control]." as the one paragraph of
/// an instant or sorcery, the inset of an adventurer card among them (CR 115.1a, 608.2c, 122.6): every card that prints it
/// is cast in a real game. Each permanent gets one placement, so a replacement applies once for it (CR 614.16), and a
/// target that stops being legal gets nothing (CR 608.2b).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FamilyName)]
public sealed class PutCountersSpellInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PutsCounters(name, seats: 2));

    private const string FamilyName = "put-counters-spell";
    private const string Soar = "Whirlwing Stormbrood // Dynamic Soar";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame()
    {
        string[] original = ["Basri's Solidarity", "Battlegrowth", "Common Bond", "Gird for Battle", "Honor", "Inspiring Roar",
            "Reap What Is Sown", "Strength of the Pack", "Titania's Boon", "Travel Preparations", Soar];
        var released = from name in ReleasedCardsAtFourSeatsInAGameTests.Names
                       let card = EmbeddedCardRepository.Shared.GetByName(name)!
                       where PrintedLines.Of(card).Any(line => Family.Read(card, line.RecordText) is not null)
                       select name;
        Family.PlayedCards().Should().BeEquivalentTo(original.Union(released));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCard_PutsItsCountersOnTheChosenPermanents(string name) => PutsCounters(name, seats: 3);

    internal static async Task PutsCounters(string name, int seats)
    {
        if (PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!) is [_, var first, var second]
            && ShieldsBeforeScry(first.Text, second.Text))
        {
            await PutShieldBeforeScry(name, seats);
            return;
        }
        if (SpellParagraphsInAGameTests.HasOptionalCountersAfterReveal(EmbeddedCardRepository.Shared.GetByName(name)!))
        {
            await SpellParagraphsInAGameTests.RevealsBeforeCounters(name, seats);
            return;
        }
        var shape = ShapeOf(name);
        await Play(shape.Targets);
        if (shape.OneOrTwo) await Play(1);
        if (shape.Counter == CounterType.Shield && shape.UpTo) await Play(0);

        async Task Play(int targets)
        {
            using var game = NewGame(seats);
            var card = Held(game, name);
            var theirs = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
            var land = (Permanent)game.Place(game.Alice, "Plains");
            var placements = game.Record<Majik.Core.Events.CounterAddedEvent>();
            game.AddMana(game.Alice, Mana);
            // Without a creature of the caster's: "you control" leaves no target, another target is an opponent's, and a group or
            // "up to" needs none (CR 601.2c, 115.6).
            Offered(game, card).Should().Be(!shape.YouControl || shape.Group || shape.UpTo);
            var mine = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
            Offered(game, card).Should().BeTrue();
            var chosen = shape.Counter == CounterType.Shield && !shape.YouControl
                ? mine.Take(2).Append(theirs).TakeLast(targets).ToArray()
                : mine.Take(targets * shape.Paragraphs).ToArray();
            (await Cast(game, card, shape)(chosen)).Should().BeTrue();
            await game.ResolveAsync();

            var given = shape.Group ? mine : chosen;
            foreach (var creature in mine.Append(theirs))
                creature.Counters.Count(shape.Counter).Should().Be(given.Contains(creature) ? shape.Count : 0);
            land.Counters.Count(shape.Counter).Should().Be(0);
            placements.Should().HaveCount(given.Length, "each permanent gets one placement");
            placements.Should().OnlyContain(placed => placed.Amount == shape.Count);
            card.Zone.Should().Be(ResolvedZone(card));
        }
    }

    internal static bool ShieldsBeforeScry(string first, string second) =>
        first == "Put a shield counter on target creature." && second == "Scry 1.";

    internal static async Task PutShieldBeforeScry(string name, int seats)
    {
        foreach (var targetLeaves in new[] { false, true })
        {
            using var game = NewGame(seats);
            var target = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
            var spell = Held(game, name);
            game.AddMana(game.Alice, "W");
            var order = new List<string>();
            game.Services.EventBus.Subscribe<CounterAddedEvent>(e =>
            {
                if (e.Target == target && e.CounterType == CounterType.Shield) order.Add("shield");
            });
            game.Services.EventBus.Subscribe<KeywordActionEvent>(e =>
            {
                if (e.Player == game.Alice && e.Action == KeywordActionFamilies.Scry && e.Amount == 1) order.Add("scry");
            });
            game.Script(game.Alice).QueueTargets([target]);

            Assert.True(await game.CastAsync(game.Alice, spell));
            if (targetLeaves) ScenarioKit.Leave(game, target);
            await game.ResolveAsync();

            // CR 608.2b–c. The spell loses both effects if its only target leaves.
            Assert.Equal(targetLeaves ? [] : new[] { "shield", "scry" }, order);
            if (targetLeaves) continue;
            var dealer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            Assert.Equal(0, DamageFunnel.Deal(target, 2, dealer));
            Assert.Equal(2, DamageFunnel.Deal(target, 2, dealer));
        }
    }

    // CR 614.16, 616.1: the replacement applies to each permanent's placement once.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_AReplacementOfCountersAppliesOncePerPermanent(string name)
    {
        if (SpellParagraphsInAGameTests.HasOptionalCountersAfterReveal(EmbeddedCardRepository.Shared.GetByName(name)!))
        {
            await SpellParagraphsInAGameTests.RevealsBeforeCounters(name, 2, extraCounters: 1);
            return;
        }
        var shape = ShapeOf(name);
        using var game = NewGame();
        var card = Held(game, name);
        var mine = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        game.Place(game.Alice, "Hardened Scales");
        game.AddMana(game.Alice, Mana);
        var chosen = shape.Chosen(mine);

        (await Cast(game, card, shape)(chosen)).Should().BeTrue();
        await game.ResolveAsync();

        foreach (var creature in shape.Group ? mine : chosen)
            creature.Counters.Count(shape.Counter).Should().Be(shape.Count + (shape.Counter == CounterType.PlusOnePlusOne ? 1 : 0));
    }

    // CR 614.17: a prohibition stops every placement, and the spell still resolves.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_WithCountersProhibited_StillResolves(string name)
    {
        if (SpellParagraphsInAGameTests.HasOptionalCountersAfterReveal(EmbeddedCardRepository.Shared.GetByName(name)!))
        {
            await SpellParagraphsInAGameTests.RevealsBeforeCounters(name, 2, prohibited: true);
            return;
        }
        var shape = ShapeOf(name);
        using var game = NewGame();
        var card = Held(game, name);
        var mine = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        game.Place(game.Alice, "Solemnity");
        game.AddMana(game.Alice, Mana);

        (await Cast(game, card, shape)(shape.Chosen(mine))).Should().BeTrue();
        await game.ResolveAsync();

        mine.Should().OnlyContain(creature => creature.Counters.Count(shape.Counter) == 0);
        card.Zone.Should().Be(ResolvedZone(card));
    }

    private static ZoneType ResolvedZone(Card card) => card.AdventureSpec?.Kind switch
    {
        InsetKind.Adventure => ZoneType.Exile,
        InsetKind.Omen => ZoneType.Library,
        _ => ZoneType.Graveyard
    };

    private const string Mana = "GGGGGGWWWW";

    /// <summary>What the card's citation says it puts counters on.</summary>
    private sealed record Shape(int Count, string Recipient, int Paragraphs, bool UsesX = false)
    {
        public CounterType Counter { get; init; } = CounterType.PlusOnePlusOne;
        public bool Group => Recipient.StartsWith("each creature", StringComparison.Ordinal);
        public bool YouControl => Recipient.EndsWith("you control", StringComparison.Ordinal);
        public bool UpTo => Recipient.Contains("up to ", StringComparison.Ordinal);
        public bool OneOrTwo => Recipient.Contains("one or two", StringComparison.Ordinal);
        public int Targets => Group ? 0
            : Recipient.Contains("up to three", StringComparison.Ordinal) ? 3 : UsesX || UpTo || OneOrTwo ? 2 : 1;
        public Permanent[] Chosen(Permanent[] mine) => mine.Take(Targets * Paragraphs).ToArray();
    }

    private static Shape ShapeOf(string name)
    {
        // A card that prints the paragraph twice chooses a creature for each (CR 601.2c).
        var lines = Family.LinesOf(name).Select(l => l.Parameters).ToList();
        var words = lines.Distinct().Should().ContainSingle().Subject;
        if (words == SupportCounters.Prefix + "X")
            return new(1, "each of up to two target creatures", lines.Count, UsesX: true);
        if (words.StartsWith(SupportCounters.Prefix, StringComparison.Ordinal))
            return new(1, $"each of up to {TargetPhraseFamily.NumberWord(int.Parse(words[SupportCounters.Prefix.Length..]))} target creatures", lines.Count);
        var shield = words.StartsWith("shield;", StringComparison.Ordinal);
        var line = (shield ? words[7..] : words).Split(';');
        return new(int.Parse(line[0]), line[1], lines.Count, UsesX: line[1].StartsWith("each of X target ", StringComparison.Ordinal))
        {
            Counter = shield ? CounterType.Shield : CounterType.PlusOnePlusOne,
        };
    }

    // CR 608.2b: "you control" is checked again as the spell resolves.
    [Fact]
    public async Task ATargetThatChangesController_GetsNoCounters_AndTheOmenGoesToTheGraveyard()
    {
        using var game = NewGame(3);
        var card = Held(game, Soar);
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var shuffles = game.Record<Majik.Core.Events.LibraryShuffledEvent>();
        game.AddMana(game.Alice, "3GG");

        (await Cast(game, card, ShapeOf(Soar))([mine])).Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(mine, game.Carol));
        await game.ResolveAsync();

        mine.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        card.Zone.Should().Be(ZoneType.Graveyard, "a spell that does not resolve is not shuffled in (CR 608.2b)");
        shuffles.Should().BeEmpty();
    }

    private static TestGame NewGame(int seats = 2) =>
        Table.New(deck: ["Plains", "Plains", "Plains", "Plains"], atLeast: seats);

    private static bool Offered(TestGame game, Card card) =>
        KeywordLines.Offer(game, game.Alice).CastOptions!.Any(option => option.CardInstanceId == card.InstanceId
                && option.Kind == CastOptions.AdventureKind)
            || card.AdventureSpec is null && KeywordLines.Offer(game, game.Alice).CastableCardIds.Contains(card.InstanceId);

    private static Card Held(TestGame game, string name) => (Card)game.Place(game.Alice, name, ZoneType.Hand);

    /// <summary>Casts the card's counters spell (an adventurer card's inset) with the chosen targets, if it has any.</summary>
    private static Func<Permanent[], Task<bool>> Cast(TestGame game, Card card, Shape shape)
    {
        var inset = card.AdventureSpec is null ? null : new AdventureAlternativeCost(card.AdventureSpec);
        return async targets =>
        {
            if (shape.UsesX) game.Script(game.Alice).QueueX(shape.Targets);
            if (!shape.Group)
            {
                if (targets.Length == 0) game.Script(game.Alice).QueueTargets([]);
                foreach (var slot in targets.Chunk(Math.Max(1, shape.Targets))) game.Script(game.Alice).QueueTargets(slot);
            }
            return await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: inset));
        };
    }
}
