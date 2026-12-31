using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class KinshipInstructionGame : TriggerInstructionGame
{
    internal const string Example = KinshipRow.Start + "you gain 4 life";
    internal override string Id => "kinship";
    internal override IReadOnlyList<string> Words => [Example];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        source.AddSubtype(CardSubtype.Elf);
        Stock(game, you, words);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var life = Life(game, p => p == you ? 4 : 0);
        var revealed = game.Record<CardRevealedEvent>();
        return times =>
        {
            life(times);
            Assert.Equal(times, revealed.Count(e => e.Viewers is null));
        };
    }

    internal static void Stock(TestGame game, Player you, string words)
    {
        foreach (var player in game.Players)
        {
            var name = player == you ? "Woodland Changeling" : "Forest";
            LookAndTakeEffectGame.Stock(game, player, [name]);
            if (player == you)
            {
                var library = (Zone)player.Zones.Library;
                library.ReorderLibraryTop(library.CardsView.OrderByDescending(card => card.Name == name).ToArray());
            }
            if (words.Contains("discards", StringComparison.Ordinal)) game.Place(player, "Island", ZoneType.Hand);
        }
        for (var i = 0; i < 8; i++)
        {
            game.Script(you).QueueYesNo(true);
            game.Script(you).QueueLibraryPick(offered => offered.SingleOrDefault());
        }
    }
}

internal sealed class KinshipEffectGame : TriggeredEffectGame
{
    internal override string Id => "kinship";
    internal override (string Trigger, string Effect) Example => ("At the beginning of your upkeep", KinshipInstructionGame.Example);

    internal override TriggeredWords? Read(string trigger, string effect) => effect.StartsWith(KinshipRow.Start, StringComparison.Ordinal)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect[KinshipRow.Start.Length..] }
        : null;

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TestGame, Observation> _games = new();

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var effect = words.OwnWords!;
        KinshipInstructionGame.Stock(game, you, effect);
        var victim = effect.Contains("damage to each creature", StringComparison.Ordinal)
            ? (Permanent)game.Place(game.Players.First(seat => seat != you), "Grizzly Bears") : null;
        var flyer = effect.StartsWith("each creature you control gains flying", StringComparison.Ordinal)
            ? (Permanent)game.Place(you, "Grizzly Bears") : null;
        _games.AddOrUpdate(game, new(source, game.Record<CardRevealedEvent>(), victim, flyer));
    }

    internal override bool ChangesUnnamed(Permanent permanent) => permanent.Name == "Grizzly Bears";

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var watch = _games.GetValue(game, _ => throw new InvalidOperationException("No kinship observer."));
        var reveals = watch.Reveals.Where(e => e.Viewers is null).ToArray();
        Assert.Equal(firings, reveals.Length);
        Assert.All(reveals, reveal => Assert.Equal("Woodland Changeling", reveal.Card.Name));
        if (firings == 0) return;
        var effect = words.OwnWords!;
        var source = watch.Source();
        var owner = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            var opponent = seat != owner;
            if (effect == "you gain 4 life" && !opponent) Assert.Equal(was[seat].Life + 4 * firings, now[seat].Life);
            if (effect == "each opponent loses 2 life" && opponent) Assert.Equal(was[seat].Life - 2 * firings, now[seat].Life);
            if (effect == "each opponent mills three cards" && opponent)
                Assert.Equal(was[seat].Library - 3 * firings, now[seat].Library);
            if (effect == "each opponent discards a card" && opponent)
                Assert.Equal(was[seat].Hand.Count - firings, now[seat].Hand.Count);
            if (effect.StartsWith("each player discards their hand,", StringComparison.Ordinal))
                Assert.Equal(4, now[seat].Hand.Count);
        }
        if (effect.StartsWith("create ", StringComparison.Ordinal))
            Assert.Equal(firings, you.Zones.Battlefield.CardsView.Count(card => card.Name == "Wolf Token"));
        if (effect.StartsWith("put a +1/+1 counter", StringComparison.Ordinal) && source?.Zone == ZoneType.Battlefield)
            Assert.Equal(firings, source.Counters.Count(CounterType.PlusOnePlusOne));
        if (source is Creature { Zone: ZoneType.Battlefield } creature && effect.Contains("gets +", StringComparison.Ordinal))
        {
            var boost = effect.Contains("+2/+2", StringComparison.Ordinal) ? 2 : 1;
            Assert.Equal(creature.BasePower + firings * boost, source.GetEffectivePower());
            Assert.Equal(creature.BaseToughness + firings * boost, source.GetEffectiveToughness());
            if (boost == 2)
            {
                Assert.True(source.HasEffectiveKeyword("Flying"));
                Assert.True(source.HasEffectiveKeyword("Vigilance"));
            }
        }
        if (watch.Victim is { } victim) Assert.Equal(ZoneType.Graveyard, victim.Zone);
        if (watch.Flyer is { } flyer) Assert.True(flyer.HasEffectiveKeyword("Flying"));
    }

    private sealed record Observation(Func<Permanent?> Source, List<CardRevealedEvent> Reveals, Permanent? Victim, Permanent? Flyer);
}
