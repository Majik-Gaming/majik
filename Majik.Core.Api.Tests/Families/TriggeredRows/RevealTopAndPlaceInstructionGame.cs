using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A player reveals their top card and it goes where its kind says (CR 701.20a). The script says yes to a "you
/// may".</summary>
internal sealed class RevealTopAndPlaceInstructionGame : TriggerInstructionGame
{
    private const string Lands = "reveal the top card of your library. If it's a land card, put it onto the battlefield. "
        + "Otherwise, put that card into your hand";
    private const string Artifacts = "reveal the top card of your library. If it's an artifact card, put it into your hand. "
        + "Otherwise, put it into your graveyard";
    private const string Permanents = "reveal the top card of your library. You may put that card onto the battlefield if "
        + "it's a permanent card with mana value 3 or less. Otherwise, put that card into your hand";
    private const string Defenders = "defending player reveals the top card of their library. "
        + "If it's a land card, that player puts it into their hand";

    private const string Hand = "reveal the top card of your library and put that card into your hand. ";
    private static readonly string[] LifeVariants =
    [
        Hand + "You lose life equal to its mana value",
        Hand + "You lose life equal to that card's mana value",
        Hand + "You lose life equal to the card's mana value",
        Hand + "You gain life equal to its mana value",
        Hand + "Each opponent loses life equal to its mana value",
        Hand + "Each opponent loses life equal to that card's mana value",
    ];

    internal bool Plays(string words) => Words.Contains(words) || LifeVariants.Contains(words);

    internal override bool IsControllerOnlyInstruction(string words) =>
        LifeVariants.Contains(words) && !words.Contains("Each opponent", StringComparison.Ordinal);

    internal override string Id => "reveal-top-and-place";

    internal override IReadOnlyList<string> Words => [Lands, Artifacts, Permanents, Defenders, LifeVariants[0]];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words == Defenders && at is not (SelfAttackEventGame or AttachedAttackEventGame or ObjectAttackEventGame)
            && !(at is BlockChangeEventGame && BlockChangeEventGame.NamesDefender(head))
            ? "CR 508.5: the event has no defending player."
            : words is Lands or Permanents && at is not (SelfAttackEventGame or SelfEntryEventGame or SelfDeathEventGame)
                ? "CR 603.2: a card put onto the battlefield could cause the event again."
                : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        foreach (var seat in game.Players)
            LookAndTakeEffectGame.Stock(game, seat, LifeVariants.Contains(words) ? ["Air Elemental"] : ["Memnite", "Howling Mine"]);
        if (words == Permanents)
            for (var i = 0; i < 8; i++) game.Script(you).QueueYesNo(true);
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) => Watch(game, you, words,
        at is BlockChangeEventGame && words == Defenders ? game.Players.Last(seat => seat != you) : null);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Watch(game, you, words, null);

    private static Action<int> Watch(TestGame game, Player you, string words, Player? defender)
    {
        var libraries = game.Players.ToDictionary(seat => seat, seat => seat.Zones.Library.CardsView.ToList());
        var life = game.Players.ToDictionary(seat => seat, seat => seat.LifeTotal);
        var loseOrGain = LifeVariants.Contains(words);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        return times =>
        {
            Assert.Empty(draws);
            Assert.Equal(times, reveals.Count);
            Assert.All(reveals, reveal => Assert.Null(reveal.Viewers));
            if (times == 0)
            {
                foreach (var (seat, library) in libraries) Assert.Equal(library, seat.Zones.Library.CardsView);
                return;
            }
            var revealer = words == Defenders ? defender ?? Assert.Single(game.Players, seat =>
                seat.Zones.Library.CardsView.Count != libraries[seat].Count || reveals[0].Player == seat) : you;
            var expected = libraries[revealer];
            foreach (var reveal in reveals)
            {
                Assert.Same(revealer, reveal.Player);
                Assert.Same(expected[0], reveal.Card);
                if (Destination(words, reveal.Card) is not { } zone) continue;
                expected.RemoveAt(0);
                Assert.Equal(zone, reveal.Card.Zone);
            }

            foreach (var (seat, library) in libraries)
            {
                Assert.Equal(library, seat.Zones.Library.CardsView);
                if (!loseOrGain) continue;
                var affects = words.Contains("Each opponent", StringComparison.Ordinal) ? seat != you : seat == you;
                var direction = words.Contains("gain", StringComparison.Ordinal) ? 1 : -1;
                var mana = reveals.Count(reveal => reveal.Card.Name == "Air Elemental") * 5;
                Assert.Equal(life[seat] + (affects ? direction * mana : 0), seat.LifeTotal);
            }
        };
    }

    private static ZoneType? Destination(string words, ICard card) => words switch
    {
        Lands => CurrentCharacteristics.HasType(card, CardType.Land) ? ZoneType.Battlefield : ZoneType.Hand,
        Artifacts => CurrentCharacteristics.HasType(card, CardType.Artifact) ? ZoneType.Hand : ZoneType.Graveyard,
        // Wastes, Memnite and Howling Mine are all permanent cards of mana value 3 or less.
        Permanents => ZoneType.Battlefield,
        _ when LifeVariants.Contains(words) => ZoneType.Hand,
        _ => CurrentCharacteristics.HasType(card, CardType.Land) ? ZoneType.Hand : null,
    };
}
