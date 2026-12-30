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
    private const string May = "you may ";
    private const string EveryCard = "exile all cards from all graveyards";
    private static bool Whole(string? words) => words is "exile target player's graveyard" or "exile target opponent's graveyard";

    [GeneratedRegex(@"^exile (?:up to (?:one|two|three|four) )?target (?:creature |artifact |land |historic |permanent )?cards?(?: with mana value 3 or less)? from (?:a graveyard|graveyards|your graveyard|a single graveyard|an opponent's graveyard|defending player's graveyard|that player's graveyard)$")]
    private static partial Regex CardTargets();

    private readonly PerGame<List<ICard>> _cards = new();
    private readonly PerGame<List<ICard>> _aimed = new();
    private readonly PerGame<ICard[]> _decoys = new();
    // A line with two events is checked after each: the firings add up.
    private readonly PerGame<int> _fired = new();

    internal override string Id => "exile-graveyard-cards";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", Every);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var optional = effect.StartsWith(May, StringComparison.Ordinal);
        var words = optional ? effect[May.Length..] : effect;
        return words is Every or EveryCard or Opponents || Whole(words) || CardTargets().IsMatch(words)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = words, Optional = optional }
            : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        ArrangeAgainst(game, you, InstructionGame.Opponent(game, you), words);

    internal void ArrangeAgainst(TestGame game, Player you, Player foe, TriggeredWords words)
    {
        var effect = words.OwnWords!;
        var (cardName, decoyName) = GraveyardExileFixtures.Cards(effect);
        var cards = game.Players.OrderBy(seat => seat != you)
            .Select(seat => game.Place(seat, cardName, ZoneType.Graveyard)).Cast<ICard>().ToList();
        _cards[game] = cards;
        if (effect is Every or EveryCard or Opponents) return;
        var own = effect.EndsWith("from your graveyard", StringComparison.Ordinal);
        var player = own ? you : effect.EndsWith("defending player's graveyard", StringComparison.Ordinal)
            || effect.EndsWith("that player's graveyard", StringComparison.Ordinal)
            ? foe : game.Players.Last(player => player != you);
        var count = GraveyardExileFixtures.Count(effect);
        var aimed = new List<ICard> { cards.First(card => card.Owner == player) };
        var decoys = own ? cards.Where(card => card.Owner != you).ToList() : [];
        aimed.AddRange(Enumerable.Range(1, Whole(effect) ? 2 : 4 * count - 1)
            .Select(_ => (ICard)game.Place(player, cardName, ZoneType.Graveyard)));
        cards.AddRange(aimed.Skip(1));
        if (decoyName is not null)
        {
            var decoy = game.Place(player, decoyName, ZoneType.Graveyard);
            decoys.Add(decoy);
            cards.Add(decoy);
        }
        _decoys[game] = decoys.ToArray();
        _aimed[game] = aimed;
        if (Whole(effect))
        {
            for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([player]);
        }
        else
            foreach (var batch in aimed.Chunk(count)) game.Script(you).QueueTargets(batch);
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
            : words.OwnWords is Every or EveryCard ? [.. cards]
            : words.OwnWords == Opponents ? [.. cards.Skip(1)]
            : Whole(words.OwnWords) ? [.. _aimed[game]]
            : [.. _aimed[game].Take(fired * GraveyardExileFixtures.Count(words.OwnWords!))];
        Assert.All(cards, card => Assert.Equal(exiled.Contains(card) ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
        if (fired > 0 && _decoys.GetValueOrDefault(game) is { Length: > 0 } decoys)
        {
            var requests = game.Script(you).TargetRequestsSeen
                .Where(request => _aimed[game].Any(card => request.LegalCandidates.Contains(card))).ToArray();
            var count = GraveyardExileFixtures.Count(words.OwnWords!);
            Assert.NotEmpty(requests);
            foreach (var request in requests)
            {
                Assert.All(decoys, decoy => Assert.DoesNotContain(decoy, request.LegalCandidates));
                // "Your graveyard" is one graveyard already: only a choice among several players' graveyards says so.
                if (count > 1)
                    Assert.Equal((0, count, !words.OwnWords!.EndsWith("from your graveyard", StringComparison.Ordinal)), (request.MinTargets, request.MaxTargets, request.SameGraveyard));
            }
        }
    }
}
