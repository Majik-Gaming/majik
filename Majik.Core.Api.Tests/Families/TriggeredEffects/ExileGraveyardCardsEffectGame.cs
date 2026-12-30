using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"exile target card from a graveyard", "exile up to one target card from a graveyard", "exile all graveyards"
/// and "exile each opponent's graveyard" (CR 404.2, 603.3d, 701.13a): each graveyard holds one card more, and exactly the
/// named ones are exiled.</summary>
internal sealed partial class ExileGraveyardCardsEffectGame : TriggeredEffectGame
{
    private const string Every = "exile all graveyards";
    private const string Opponents = "exile each opponent's graveyard";
    private const string May = "you may exile target card from a graveyard";

    private readonly Dictionary<TestGame, List<ICard>> _cards = [];
    private readonly Dictionary<TestGame, List<ICard>> _aimed = [];
    // A line with two events is checked after each: the firings add up.
    private readonly Dictionary<TestGame, int> _fired = [];

    internal override string Id => "exile-graveyard-cards";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", Every);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect is Every or Opponents or May or "exile target card from a graveyard" or "exile up to one target card from a graveyard"
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Optional = effect == May }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        // Seat order, "you" first: one card each, and the targeted one is the last opponent's.
        var cards = game.Players.OrderBy(seat => seat != you)
            .Select(seat => game.Place(seat, "Grizzly Bears", ZoneType.Graveyard)).Cast<ICard>().ToList();
        _cards[game] = cards;
        if (words.OwnWords is Every or Opponents) return;
        // One firing each, and a trigger that fires again aims at a card still there.
        var aimed = new List<ICard> { cards[^1] };
        aimed.AddRange(Enumerable.Range(1, 3)
            .Select(_ => (ICard)game.Place((Player)cards[^1].Owner!, "Grizzly Bears", ZoneType.Graveyard)));
        cards.AddRange(aimed.Skip(1));
        _aimed[game] = aimed;
        foreach (var card in aimed) game.Script(you).QueueTargets([card]);
    }

    // The instructions these games were written for. Any other wording with one of them is played only if it reads here.
    internal static bool PlaysLine(CardEntity card, PrintedLine line)
    {
        var text = SelfReference.Normalise(line.Text, card);
        if (!Instruction().IsMatch(text) || text.Contains(" If it was ", StringComparison.Ordinal)) return true;
        // A hand-written card's own trigger needs its own proof: it can split one printed event into two abilities.
        if (NamedCardFactory.DeclaredDefinitionOf(card.Name) is null && EmbeddedCardRepository.HasFactory(card.Name)) return false;
        try { return TriggeredWords.Of(text).Own is ExileGraveyardCardsEffectGame; }
        catch (NotSupportedException) { return false; }
    }

    [GeneratedRegex(@"exile (?:(?:up to one )?target card from a graveyard|all graveyards|each opponent's graveyard)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Instruction();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var cards = _cards[game];
        var fired = _fired[game] = _fired.GetValueOrDefault(game) + firings;
        ICard[] exiled = fired == 0 ? []
            : words.OwnWords == Every ? [.. cards]
            : words.OwnWords == Opponents ? [.. cards.Skip(1)]
            : [.. _aimed[game].Take(fired)];
        Assert.All(cards, card => Assert.Equal(exiled.Contains(card) ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
    }
}
