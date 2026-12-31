using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Each player draws" and "each opponent draws" (CR 121.1, 121.2c): every seat's hand by itself.</summary>
internal sealed class PlayersDrawInstructionGame : TriggerInstructionGame
{
    private readonly PerGame<string> _heads = new();

    internal override string Id => "players-draw";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words == Optional ? at is WatchedCombatDamageEventGame ? null : "CR 603.5: the chooser is the dealer's controller."
        : words == EventPair ? at.NoCombatDamageAmount(head) ?? at.NoNamedPlayer(head) : at is PlayerDrawsEventGame
            ? PlayerDrawsEventGame.DrawAgain(head, drawsForOtherPlayers: true)
            : null;

    internal override IReadOnlyList<string> Words =>
        ["each player draws a card", "each player draws two cards", "each opponent draws a card",
            "target opponent draws a card", Paired, EventPair, Optional];

    internal const string Optional = "its controller may draw a card";

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words != Optional ? base.HeadsFor(at, words)
        : at is WatchedCombatDamageEventGame
            ? [WatchedCombatDamageEventGame.AnyCreature, WatchedCombatDamageEventGame.AnySliver] : [];

    private const string Paired = "you and target opponent each draw a card";
    private const string EventPair = "you and that player each draw that many cards";

    private static bool HasTarget(string words) => words.StartsWith("target ", StringComparison.Ordinal) || words == Paired;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        _heads[game] = head;
        if (words == Optional)
            for (var i = 0; i < 2; i++) game.Script(you).QueueYesNo(true);
        if (!HasTarget(words)) return;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([Opponents(game, you)[0]]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = game.Players.Select(seat => (seat, seat.Zones.Hand.GetCards().Count())).ToArray();
        var target = HasTarget(words) ? Opponents(game, you)[0] : null;
        var eventPair = words == EventPair;
        var eventPlayer = eventPair ? InstructionGame.Opponent(game, you) : null;
        var cards = eventPair ? HitDamage(game, source) : Number(words);
        var everyone = words.StartsWith("each player", StringComparison.Ordinal);
        // Two cards to each other opponent are their second card of the turn: each of those is a trigger of its own.
        var more = cards == 2 && _heads.TryGetValue(game, out var head)
            && head == "Whenever an opponent draws their second card each turn"
            ? game.Players.Count - 2 : 0;
        return times =>
        {
            if (words == Paired && times > 0)
            {
                var requests = game.Script(you).TargetRequestsSeen
                    .Where(request => request.Effect is EffectDef.PlayersDraw { Who: Drawers.YouAnd }).ToArray();
                Assert.NotEmpty(requests);
                Assert.All(requests, request =>
                {
                    Assert.Contains(target, request.LegalCandidates);
                    Assert.All(request.LegalCandidates, candidate => Assert.IsType<Player>(candidate));
                    Assert.DoesNotContain(you, request.LegalCandidates);
                });
            }
            foreach (var (seat, hand) in before)
            {
                var draws = words == Optional ? seat == you : eventPair ? seat == you || seat == eventPlayer : everyone || (target is null ? seat != you : seat == target || words == Paired && seat == you);
                var expected = hand + (draws ? (eventPair && times > 0 ? 1 : times) * (1 + more) * cards : 0);
                var actual = seat.Zones.Hand.GetCards().Count();
                if (expected != actual) Assert.Fail($"{source.Name}, {words}: expected {expected} cards in {seat.Name}'s hand, found {actual}.");
            }
        };
    }
}
