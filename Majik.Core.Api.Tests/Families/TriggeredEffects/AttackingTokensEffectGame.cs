using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttackingTokensEffectGame : TriggeredEffectGame
{
    private const string Head = "for each opponent you attacked this turn, ";
    private const string Entry = "tapped and attacking ";

    internal override string Id => "attacking-token-batch";

    internal override (string Trigger, string Effect) Example => ("Whenever you attack", AttackingTokenBatchInAGameTests.Words);

    internal static TriggeredCreatureToken? TokenOf(string effect)
    {
        if (!effect.StartsWith(Head, StringComparison.Ordinal)) return null;
        var body = effect[Head.Length..];
        if (!body.Contains(Entry, StringComparison.Ordinal)) return null;
        return TriggeredCreatureToken.Read(body.Replace(Entry, "", StringComparison.Ordinal));
    }

    internal static int Count(Player you) => new QuantityDef.OpponentsAttackedThisTurn().For(you);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        TokenOf(effect) is not null ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var token = TokenOf(words.OwnWords!)!;
        // A copy of the source can already be a token when the attack is declared.
        var seat = game.Players.ToList().IndexOf(you);
        var presentBefore = was[seat].Battlefield.CountBy(name => name).ToDictionary();
        var entrants = new List<Permanent>();
        foreach (var permanent in you.Zones.Battlefield.CardsView.OfType<Permanent>())
        {
            if (presentBefore.TryGetValue(permanent.Name, out var count) && count > 0)
                presentBefore[permanent.Name] = count - 1;
            else
                entrants.Add(permanent);
        }
        token.Compare(you, entrants, Count(you) * firings * (words.Doubler == you ? 2 : 1));
        Assert.All(entrants, card => Assert.True(card.IsTapped));
    }
}
