using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "return target ... card from your graveyard to your hand" or "to the battlefield", and "put target ... on top of your
/// library", as a card prints them (CR 400.7, 603.3d, 608.2b). Every seat has a graveyard of unlike cards; what each
/// choice offers is exactly the cards of your graveyard the words name, read here apart from the engine's reader, and
/// never the source after "another".
/// </summary>
internal sealed partial class GraveyardReturnEffectGame : TriggeredEffectGame
{
    private const string ModifiedCount = "the number of modified creatures you control";

    // The cards the words are read on. The first of a kind is what is chosen: it changes nothing but the zone it is in.
    private static readonly string[] Stock =
    [
        "Grizzly Bears", "Hill Giant", "Ornithopter", "Mind Stone", "Phyrexian Arena", "Glorious Anthem", "Forest", "Island",
        "Lava Spike", "Divination", "Opt", "Lightning Bolt", "Kodama's Reach", "Walking Corpse", "Llanowar Elves", "Serra Angel",
        "White Knight", "Goblin Guide", "Vampire Nighthawk", "Selfless Spirit", "Cateran Brute", "Tombstone, Career Criminal",
    ];

    private static readonly ConditionalWeakTable<TestGame, List<Card>> Choices = [];
    private readonly PerGame<NamedGraveyardReturnObserver> _named = new();

    private static readonly ConditionalWeakTable<TestGame, Words> Asked = [];

    // Every card put into a graveyard here: what is not chosen stays there.
    private static readonly ConditionalWeakTable<TestGame, List<Card>> Stocked = [];

    [GeneratedRegex(@"^(?<may>you may )?(?:return|put) (?<subject>(?:another |up to (?:one|two) )?target .*?cards?(?: with mana value (?:(?:\d+|X) or less|less than or equal to (?<power>[^,]+)))?) from your graveyard (?<to>to your hand|to the battlefield(?: tapped)?|on (?:top|the bottom) of your library)(?:, where X is (?<bound>.+))?$")]
    private static partial Regex Returns();

    internal override string Id => "graveyard-return";

    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "return target artifact card from your graveyard to your hand");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Returns().IsMatch(effect) || NamedGraveyardReturnObserver.Reads(effect)
            ? new(trigger, "~", 0, 0, [], null, 0, [])
                { Own = this, Optional = effect.StartsWith("you may ", StringComparison.Ordinal), OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        if (NamedGraveyardReturnObserver.Reads(words.OwnWords!))
        {
            _named[game] = new(game, you, words.OwnWords!);
            return;
        }
        // Yours several times over: a line watching many departures takes a card for each.
        var stocked = Stocked.GetOrCreateValue(game);
        foreach (var player in game.Players)
            for (var copy = player == you ? 0 : 23; copy < 24; copy++)
                foreach (var name in Stock)
                    stocked.Add((Card)game.Place(player, name, ZoneType.Graveyard));
        var match = Returns().Match(words.OwnWords!);
        var subject = match.Groups["subject"].Value;
        var amount = match.Groups["bound"].Success ? match.Groups["bound"].Value : match.Groups["power"].Value;
        var bearer = source();
        var origin = bearer?.Ref;
        if (amount == "the amount of life you gained this turn") LifeGainEventGame.Gain(game, you, 3);
        if (amount == ModifiedCount) bearer?.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var hits = amount == "the amount of damage this creature dealt to that player" ? game.Record<CombatDamageDealtEvent>() : null;
        var picks = subject.StartsWith("up to two ", StringComparison.Ordinal) ? 2 : 1;
        var to = match.Groups["to"].Value;
        Asked.GetOrCreateValue(game).Value = (to == "to your hand" ? ZoneType.Hand
            : to.EndsWith("of your library", StringComparison.Ordinal) ? ZoneType.Library : ZoneType.Battlefield, picks,
            to.EndsWith(" tapped", StringComparison.Ordinal));
        var chosen = Choices.GetOrCreateValue(game);
        game.Script(you).OtherTargets = request =>
        {
            int? limit = amount switch
            {
                "the amount of life you gained this turn" => you.LifeGainedThisTurn,
                "the number of players you attacked this combat" => CombatStatus.Of(you)?.OpponentsAttackedBy(you).Count,
                ModifiedCount => CountModified(you),
                "the amount of damage this creature dealt to that player" => hits!.Last(hit => hit.Source == bearer).Amount,
                "" => GraveyardReturnSpellGame.AnnouncesX(subject) ? 0 : null,
                _ when bearer is { IsPresentOnBattlefield: true } && bearer.Ref == origin => bearer.GetEffectivePower(),
                _ when bearer is not null && origin is { } named => ObjectViews.LastSeen(bearer, named)?.Status.Power,
                _ => 0,
            };
            var expected = GraveyardReturnSpellGame.Named(you, subject, limit)
                .Where(card => !subject.StartsWith("another ", StringComparison.Ordinal) || !ReferenceEquals(card, source()))
                .Where(card => !chosen.Contains(card)).ToList();
            // "target creature card" may be the source's own card (CR 400.7e). The reading above knows no fixture's mana value.
            if (!subject.StartsWith("another ", StringComparison.Ordinal) && source() is Card { Zone: ZoneType.Graveyard } own
                && ReferenceEquals(own.Owner, you) && !expected.Contains(own) && subject.Contains("creature card", StringComparison.Ordinal)
                && (limit is null || CurrentCharacteristics.ManaValue(own) <= limit)
                && EmbeddedCardRepository.Shared.GetByName(own.Name) is null)
                expected.Add(own);
            Assert.NotEmpty(expected);
            Assert.True(expected.ToHashSet().SetEquals(request.LegalCandidates.Cast<Card>()), $"offered [{string.Join(", ", request.LegalCandidates.Cast<Card>().Select(c => c.Name + (ReferenceEquals(c, source()) ? "*" : "")))}] for [{string.Join(", ", expected.Select(c => c.Name + (ReferenceEquals(c, source()) ? "*" : "")))}]");
            // The source might leave before resolution. Keep this game on the path where the return still happens.
            IEnumerable<Card> ranked = amount == ModifiedCount ? expected.OrderBy(CurrentCharacteristics.ManaValue) : expected;
            var taken = ranked.Take(picks).ToArray();
            chosen.AddRange(taken);
            return [.. taken];
        };
    }

    private static int CountModified(Player you) => you.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Count(creature => creature.IsPresentOnBattlefield && creature.Controller == you && creature.HasType(CardType.Creature)
            && (creature.Counters.HasAny || creature.Attachments.Any(attachment => attachment.IsPresentOnBattlefield
                && (attachment.HasSubtype(CardSubtype.Equipment)
                    || attachment.HasSubtype(CardSubtype.Aura) && attachment.Controller == you))));

    // The cards these firings chose, and no other, went where the words say. The cards are named, not counted: an Aura whose
    // creature died joins the graveyard while the ability resolves (CR 704.5m) and a token that died leaves it (CR 704.5d).
    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        if (NamedGraveyardReturnObserver.Reads(words.OwnWords!))
        {
            _named[game].Check(firings);
            return;
        }
        var (to, picks, tapped) = Asked.GetOrCreateValue(game).Value;
        var chosen = Choices.GetOrCreateValue(game);
        var moved = chosen.TakeLast(firings * picks).ToArray();
        Assert.Equal(firings * picks, moved.Length);
        Assert.All(moved, card => Assert.Equal((to, you), (card.Zone, card.Owner)));
        if (to == ZoneType.Library)
        {
            var library = you.Zones.Library.GetCards().Cast<Card>();
            var bottom = words.OwnWords!.EndsWith("on the bottom of your library", StringComparison.Ordinal);
            Assert.Equal(moved.ToHashSet(), (bottom ? library.TakeLast(moved.Length) : library.Take(moved.Length)).ToHashSet());
        }
        if (to == ZoneType.Battlefield)
        {
            // CR 614.12: an opponent's Thalia, Heretic Cathar has your creatures and nonbasic lands enter tapped.
            var slowed = game.Players.Any(seat => !ReferenceEquals(seat, you)
                && seat.Zones.Battlefield.GetCards().Any(card => card.Name == "Thalia, Heretic Cathar"));
            Assert.All(moved.Cast<Permanent>(), card => Assert.Equal(
                (you, tapped || slowed && (card.HasType(CardType.Creature)
                    || card.HasType(CardType.Land) && !card.HasSupertype(CardSupertype.Basic))),
                (card.Controller, card.IsTapped)));
        }
        Assert.All(Stocked.GetOrCreateValue(game).Except(chosen), card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.All(chosen.SkipLast(moved.Length), card => Assert.Equal(to, card.Zone));

        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            string[] Here(ZoneType zone) => seat == mine && to == zone ? [.. moved.Select(card => card.Name)] : [];
            Assert.Equal(was[seat].Hand.Concat(Here(ZoneType.Hand)).Order(), now[seat].Hand.Order());
            Assert.Equal(was[seat].Library + Here(ZoneType.Library).Length, now[seat].Library);
            // Nothing else enters. What was there is compared permanent by permanent by the games.
            var entered = now[seat].Battlefield.ToList();
            foreach (var name in was[seat].Battlefield) entered.Remove(name);
            Assert.Equal(Here(ZoneType.Battlefield).Order(), entered.Order());
            Assert.Equal((was[seat].Life, was[seat].Exile), (now[seat].Life, now[seat].Exile));
        }
    }

    private sealed class Words
    {
        public (ZoneType To, int Picks, bool Tapped) Value { get; set; }
    }
}
