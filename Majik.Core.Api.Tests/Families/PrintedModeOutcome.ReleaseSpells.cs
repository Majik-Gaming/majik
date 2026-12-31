using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    private readonly List<Action<string>> _releaseChecks = [];

    [GeneratedRegex(@"^Look at the top (?<count>two|three|four|five) cards of (?<owner>your|target opponent's) library, then put them back in any order$")]
    private static partial Regex ModeReorder();

    private bool FollowModeLook(string words, IReadOnlyList<object> picks,
        IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        if (ModeReorder().Match(words) is { Success: true } reorder)
        {
            var owner = reorder.Groups["owner"].Value == "your" ? You : PickPlayer(picks, offered, ref slot, opponentOnly: true);
            var count = Number(reorder.Groups["count"].Value);
            var prefix = owner.Zones.Library.CardsView.Take(count).ToArray();
            var expected = prefix.Reverse().Concat(owner.Zones.Library.CardsView.Skip(count)).ToArray();
            var log = new DecisionLog();
            log.Attach(_game.Game);
            _game.Script(You).QueueChoice(options =>
            {
                Assert.Equal(prefix, options.Cast<ICard>());
                Assert.All(prefix, card =>
                {
                    Assert.True(SeatCardView.Of(You, card).MayKnowFace);
                    Assert.All(_game.Players.Where(player => player != You),
                        player => Assert.False(SeatCardView.Of(player, card).MayKnowFace));
                });
                return options.Reverse().ToArray();
            });
            _releaseChecks.Add(context =>
            {
                var order = log.Entries.Select(entry => entry.Decision).OfType<ChooseOrder<ICard>>()
                    .Single(question => question.Items.SequenceEqual(prefix));
                Assert.Same(You, order.For);
                owner.Zones.Library.CardsView.Should().Equal(expected, context);
            });
            return true;
        }
        if (!LookAssignmentsObserver.Reads(words)) return false;

        var observer = new LookAssignmentsObserver(_game, You, words);
        observer.Queue();
        var countLooked = Number(words.Split(' ')[4]);
        var looked = You.Zones.Library.CardsView.Take(countLooked).ToArray();
        var toBottom = words.Contains(" on the bottom of your library", StringComparison.Ordinal);
        foreach (var card in looked)
        {
            var zone = ReferenceEquals(card, looked[^1]) ? ZoneType.Hand : toBottom ? ZoneType.Library : ZoneType.Graveyard;
            if (zone == ZoneType.Library) continue;
            _library[You]--;
            _rows.Add(new Row(card.Name, Table[card.Name], You, zone, card));
        }
        _releaseChecks.Add(_ => observer.Check());
        return true;
    }

    [GeneratedRegex(@"^Target (?<seat>player|opponent) reveals their hand\. You choose an? (?:(?<quality>.+) )?card from it\. That player discards that card$")]
    private static partial Regex RevealedDiscard();

    private bool FollowRevealedHand(string words, IReadOnlyList<object> picks,
        IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        if (RevealedDiscard().Match(words) is not { Success: true } discard) return false;

        // CR 701.9b: these words give the choice to the caster.
        var target = PickPlayer(picks, offered, ref slot, opponentOnly: discard.Groups["seat"].Value == "opponent");
        var hand = _rows.Where(row => row.Owner == target && row.Zone == ZoneType.Hand).ToArray();
        var quality = discard.Groups["quality"].Value;
        var eligible = hand.Where(row => RevealedHandSpellGame.Describes(
            EmbeddedCardRepository.Shared.GetByName(row.Name)!, quality)).ToArray();
        var chosen = eligible.LastOrDefault();
        var reveals = _game.Record<CardRevealedEvent>();
        if (chosen is not null)
        {
            _game.Script(You).QueueFromRevealed((shown, legal) =>
            {
                shown.Should().BeEquivalentTo(hand.Select(row => row.Live));
                legal.Should().BeEquivalentTo(eligible.Select(row => row.Live));
                return (ICard)chosen.Live!;
            });
            chosen.Zone = ZoneType.Graveyard;
        }
        _releaseChecks.Add(context => reveals.Where(reveal => reveal.From == ZoneType.Hand)
            .Select(reveal => reveal.Card).Should().BeEquivalentTo(hand.Select(row => row.Live), context));
        return true;
    }

    [GeneratedRegex(@"^Mill (?<count>one|two|three|four|five) cards, then draw a card$")]
    private static partial Regex MillAndDraw();

    private bool FollowReleaseInstruction(string words, IReadOnlyList<object> picks,
        IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        if (words.Split(' ') is ["Each", "opponent", "loses", var life, "life"])
        {
            foreach (var foe in _game.Players.Where(player => player != You)) _life[foe] -= Number(life);
            return true;
        }
        if (MillAndDraw().Match(words) is { Success: true } mill)
        {
            var milled = You.Zones.Library.CardsView.Take(Number(mill.Groups["count"].Value)).ToArray();
            var expectedDraw = You.Zones.Library.CardsView.Skip(milled.Length).FirstOrDefault();
            var draws = _game.Record<CardDrawnEvent>();
            foreach (var card in milled)
                _rows.Add(new Row(card.Name, Table[card.Name], You, ZoneType.Graveyard, card));
            _library[You] -= milled.Length;
            if (expectedDraw is not null) FromLibrary(You, 1);
            _releaseChecks.Add(context =>
            {
                draws.Select(draw => draw.Card).Should().Equal(expectedDraw is null ? [] : [expectedDraw], context);
                You.Zones.Graveyard.CardsView.Should().Contain(milled, context);
            });
            return true;
        }

        if (words == "Search your library for a basic land card, put it onto the battlefield tapped, then shuffle")
        {
            ExpectTappedBasic(You);
            return true;
        }
        if (words == "Its controller may search their library for a basic land card, put it onto the battlefield tapped, then shuffle")
        {
            var target = (Permanent)picks[slot - 1];
            var controller = target.Controller!;
            _game.Script(controller).QueueYesNo(true);
            ExpectTappedBasic(controller);
            return true;
        }

        if (words == "Put a +1/+1 counter on each of up to two target creatures")
        {
            Pick("creature", picks, offered, ref slot)!.Plus++;
            return true;
        }
        if (words != "Proliferate") return false;

        // CR 701.34a: the counters put on by an earlier mode are visible to this choice.
        var chosen = _rows.Where(row => row is { Zone: ZoneType.Battlefield, Plus: > 0 }).ToArray();
        foreach (var row in chosen) row.Plus++;
        var opponent = _game.Bob;
        int poison = opponent.PoisonCounters, energy = opponent.EnergyCounters;
        _game.Script(You).QueueChoice(options =>
        {
            Assert.Contains(opponent, options);
            Assert.All(chosen, row => Assert.Contains(row.Live!, options));
            return [.. chosen.Select(row => row.Live!), opponent];
        });
        _releaseChecks.Add(_ =>
        {
            Assert.Equal(poison + 1, opponent.PoisonCounters);
            Assert.Equal(energy + 1, opponent.EnergyCounters);
        });
        return true;
    }

    private void ExpectTappedBasic(Majik.Core.Players.Player player)
    {
        var land = player.Zones.Library.CardsView.First(card => card.Name == "Forest");
        _game.Script(player).QueueLibraryPick(cards => cards.Single(card => ReferenceEquals(card, land)));
        _rows.Add(new Row(land.Name, Table[land.Name], player, ZoneType.Battlefield, land) { Tapped = true });
        _library[player]--;
        ExpectShuffle(player);
    }
}
