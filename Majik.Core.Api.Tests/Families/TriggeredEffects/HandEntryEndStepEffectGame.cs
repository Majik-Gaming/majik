using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The initial firing chooses from its controller's hand. The separate end-step and reflexive firings are
/// exercised in <see cref="HandEntryEndStepInAGameTests"/> (CR 603.7, 603.12).</summary>
internal sealed class HandEntryEndStepEffectGame : TriggeredEffectGame
{
    private const string Front = "you may put a ";
    private const string Entry = " card from your hand onto the battlefield";
    private const string Rider = ". At the beginning of the next end step, put it on the bottom of your library. When you do, draw a card";
    private readonly ConditionalWeakTable<TestGame, List<Permanent>> _choices = new();

    internal override string Id => "hand-entry-end-step";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", Front + "creature" + Entry + ". That creature gains haste" + Rider);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect.StartsWith(Front, StringComparison.Ordinal) && effect.EndsWith(Rider, StringComparison.Ordinal)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    private static string EntryWords(TriggeredWords words)
    {
        var effect = words.OwnWords!;
        return effect[..effect.IndexOf(". ", StringComparison.Ordinal)];
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var (noun, _) = HandCards.Read(EntryWords(words));
        var (match, _) = HandCards.Of(noun);
        var choices = _choices.GetOrCreateValue(game);
        for (var i = 0; i < 6; i++)
        {
            var card = (Permanent)HandCards.Hold(game, you, match);
            choices.Add(card);
            game.Script(you).QueueFromHand(card);
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var entered = _choices.GetOrCreateValue(game).Where(card => card.IsPresentOnBattlefield).ToArray();
        Assert.Equal(firings, entered.Length);
        var haste = words.OwnWords!.Contains(" gains haste", StringComparison.Ordinal);
        var (noun, tapped) = HandCards.Read(EntryWords(words));
        // CR 614.12: the family's replacement game has an opponent's Thalia, Heretic Cathar.
        var slowed = noun == "creature" && game.Players.Any(seat => seat != you
            && seat.Zones.Battlefield.CardsView.Any(card => card.Name == "Thalia, Heretic Cathar"));
        Assert.All(entered, card => Assert.Equal((you, tapped || slowed, haste),
            (card.Controller, card.IsTapped, card.HasEffectiveKeyword("Haste"))));
        var index = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count - (seat == index ? firings : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Library, now[seat].Library);
        }
    }
}
