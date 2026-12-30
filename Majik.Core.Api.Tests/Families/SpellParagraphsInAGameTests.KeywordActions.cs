using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SpellParagraphsInAGameTests
{
    [GeneratedRegex(@"^Put (?<count>two|three|four) \+1/\+1 counters on up to one target creature\.$")]
    private static partial Regex OptionalCountersRider();

    internal static bool HasOptionalCountersAfterReveal(CardEntity card) =>
        Lines(card.Name).Select(line => line.Text).ToArray() is [var hand, var counters]
        && OptionalCountersRider().IsMatch(counters) && RevealThenRider(hand, counters);

    internal static Task RevealsBeforeCounters(string name, int seats, int extraCounters = 0, bool prohibited = false)
    {
        var lines = Lines(name);
        return RevealsBeforeTheRider(name, seats, lines[0].Text, lines[1].Text, extraCounters, prohibited);
    }

    private static bool RevealThenRider(string first, string rider) =>
        first.StartsWith("Target opponent reveals their hand.", StringComparison.Ordinal)
        && first.EndsWith("That player discards that card.", StringComparison.Ordinal)
        && (PredefinedTokenWords.Read(rider.TrimEnd('.')) is not null
            || FixedKeywordWords.Read(rider.TrimEnd('.')) is { Game: AmassKeywordGame }
            || OptionalCountersRider().IsMatch(rider));

    private static async Task RevealsBeforeTheRider(string name, int seats, string first, string rider,
        int extraCounters = 0, bool prohibited = false)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var arranged = BoardSpellGame.Of(Row(name), first)!(game, [you], opponent);
        var counters = OptionalCountersRider().Match(rider);
        var recipient = counters.Success ? (Permanent)game.Place(you, "Hill Giant") : null;
        if (extraCounters > 0) game.Place(you, "Hardened Scales");
        if (prohibited) game.Place(you, "Solemnity");
        var tokens = PredefinedTokenWords.Read(rider.TrimEnd('.'))?.Watch(game, you);
        var amass = FixedKeywordWords.Read(rider.TrimEnd('.'));
        var view = amass?.Watch(game, you, source: null, chosen: null);
        var discarded = game.Record<DiscardedEvent>();
        var seen = new List<bool>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true })
                seen.Add(discarded.Count == 1);
        });
        game.Services.EventBus.Subscribe<CounterAddedEvent>(added =>
        {
            if (recipient is not null && added.Target == recipient) seen.Add(discarded.Count == 1);
        });
        var spell = InHand(game, name);
        game.AddMana(you, Row(name).ManaCost!);
        Assert.True(await game.CastAsync(you, spell, recipient is null ? [opponent] : [opponent, recipient]));
        await game.ResolveAsync();

        await arranged.Then();
        Assert.Equal(arranged.Expected, arranged.Observe());
        if (prohibited) Assert.Empty(seen);
        else Assert.True(Assert.Single(seen));
        Assert.Same(opponent, Assert.Single(discarded).Player);
        tokens?.Invoke(1);
        view?.Invoke(1);
        if (amass is not null)
        {
            var kind = Enum.Parse<CardSubtype>(rider.Split(' ')[1].TrimEnd('s'), ignoreCase: true);
            var army = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>());
            Assert.True(army.HasSubtype(kind));
            Assert.Equal(amass.Count, army.Counters.Count(CounterType.PlusOnePlusOne));
        }
        if (recipient is not null)
        {
            var count = counters.Groups["count"].Value switch { "two" => 2, "three" => 3, _ => 4 };
            Assert.Equal(prohibited ? 0 : count + extraCounters, recipient.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    private static async Task ReturnsThenAmasses(string name, int seats, string returnLine, int amount)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        var returnsToHand = returnLine.EndsWith("to your hand.", StringComparison.Ordinal);
        var target = game.Place(you, returnsToHand ? "Grizzly Bears" : "Lightning Bolt", ZoneType.Graveyard);
        var spell = InHand(game, name);
        ZoneType? zoneAtAmass = null;
        bool onTopAtAmass = false;
        game.Services.EventBus.Subscribe<KeywordActionEvent>(effect =>
        {
            if (effect.Action != "amass") return;
            Assert.Same(you, effect.Player);
            Assert.Equal(amount, effect.Amount);
            zoneAtAmass = target.Zone;
            onTopAtAmass = ReferenceEquals(you.Zones.Library.CardsView.FirstOrDefault(), target);
        });

        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
        Assert.True(await game.CastAsync(you, spell, target));
        await game.ResolveAsync();

        Assert.Equal(returnsToHand ? ZoneType.Hand : ZoneType.Library, zoneAtAmass);
        if (!returnsToHand) Assert.True(onTopAtAmass);
    }
}
