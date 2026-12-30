using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Cards handed out after a reveal or a mill, on the cards that print it (CR 608.2c, 701.17c, 701.20a). The
/// words the product's instruction games play are checked by them.</summary>
internal sealed class OrderedLibraryPicksEffectGame : TriggeredEffectGame
{
    private const string RevealFour = "reveal the top four cards of your library. You may put a land card from among them "
        + "into your hand. Put the rest into your graveyard";

    private const string DrawThree = "draw three cards, then put two cards from your hand on top of your library "
        + "in any order";

    // Mill-then-take wordings the product's instruction game plays by its watch, though it prints others.
    private static readonly string[] Mills =
    [
        "mill three cards. You may put a permanent card from among them into your hand",
        "mill three cards, then you may put an artifact or land card from among the milled cards into your hand",
    ];

    private static readonly ConditionalWeakTable<TestGame, Watching> Games = [];

    internal override string Id => "ordered-library-picks";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", RevealFour);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect is RevealFour or DrawThree || Played(effect) is not null
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        Games.AddOrUpdate(game, new Watching(you));
        if (Played(words.OwnWords!) is { } instruction)
        {
            instruction.Arrange(game, you, null!, words.Trigger, words.OwnWords!);
            return;
        }

        if (words.OwnWords == DrawThree) return;
        LookAndTakeEffectGame.Stock(game, you, ["Grizzly Bears"]);
        for (var i = 0; i < 4; i++) game.Script(you).QueueFromRevealed((_, lands) => lands[0]);
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var watching = Games.TryGetValue(game, out var found) ? found : throw new InvalidOperationException("Not arranged.");
        watching.Happened = Played(words.OwnWords!) is { } instruction
            ? instruction.Watch(game, watching.You, null!, words.OwnWords!)
            : words.OwnWords == DrawThree ? WatchDrawThree(game, watching.You) : WatchRevealFour(game, watching.You);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings) => Games.GetOrCreateValue(game).Happened!(firings);

    private static TriggerInstructionGame? Played(string effect) => TriggerInstructionGame.All.SingleOrDefault(game =>
        game is MillThenTakeInstructionGame && (game.Words.Contains(effect) || Mills.Contains(effect))
        || game is RevealTopAndPlaceInstructionGame && game.Words.Contains(effect));

    private static Action<int> WatchRevealFour(TestGame game, Player you)
    {
        var library = you.Zones.Library.CardsView.ToArray();
        var hand = you.Zones.Hand.CardsView.Count;
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        return times =>
        {
            Assert.Empty(draws);
            var seen = library.Take(4 * times).ToArray();
            Assert.Equal(seen, reveals.Select(reveal => reveal.Card));
            Assert.Equal(library.Skip(4 * times), you.Zones.Library.CardsView);
            var taken = seen.Where(card => card.Zone == ZoneType.Hand).ToArray();
            Assert.Equal(times, taken.Length);
            Assert.All(taken, card => Assert.True(card.HasType(CardType.Land)));
            Assert.Equal(hand + times, you.Zones.Hand.CardsView.Count);
            Assert.All(seen.Except(taken), card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        };
    }

    // CR 121.1, 401.4: three drawn and two of the hand back on top, shown to nobody.
    private static Action<int> WatchDrawThree(TestGame game, Player you)
    {
        var library = you.Zones.Library.CardsView.ToArray();
        var hand = you.Zones.Hand.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        return times =>
        {
            Assert.Empty(reveals);
            Assert.Equal(3 * times, draws.Count);
            Assert.Equal(hand.Length + times, you.Zones.Hand.CardsView.Count);
            Assert.Equal(library.Length - times, you.Zones.Library.CardsView.Count);
            if (times != 1) return;
            var after = you.Zones.Library.CardsView;
            Assert.Equal(library.Skip(3), after.Skip(2));
            var held = hand.Concat(library.Take(3)).ToArray();
            Assert.All(after.Take(2), card => Assert.Contains(card, held));
        };
    }

    private sealed class Watching
    {
        public Watching() : this(null!) { }
        public Watching(Player you) => You = you;
        public Player You { get; }
        public Action<int>? Happened { get; set; }
    }
}
