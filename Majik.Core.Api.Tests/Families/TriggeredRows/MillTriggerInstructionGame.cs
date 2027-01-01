using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class MillTriggerInstructionGame : TriggerInstructionGame
{
    internal override string Id => "players-mill";
    internal override IReadOnlyList<string> Words =>
        ["mill two cards", "each player mills a card", "each opponent mills two cards", "target player mills two cards",
            "target opponent mills a card", "that player mills a card", "defending player mills a card", EventCount,
            ThatPermanentsController];

    private const string EventCount = "that player mills that many cards";
    private const string ThatPermanentsController = "that permanent's controller mills a card";

    // Mesmeric Orb: the words are printed after an untap of any permanent only.
    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words != ThatPermanentsController ? base.HeadsFor(at, words)
            : at is BecomesTappedEventGame ? [BecomesTappedEventGame.UntappedPermanent] : [];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words == EventCount ? at.NoDamageAmount(head) ?? at.NoNamedPlayer(head)
        : words.StartsWith("that player ", StringComparison.Ordinal) ? at.NoNamedPlayer(head)
        : words.StartsWith("defending player ", StringComparison.Ordinal)
            && at is not (SelfAttackEventGame or AttachedAttackEventGame or ObjectAttackEventGame)
            && !(at is BlockChangeEventGame && BlockChangeEventGame.NamesDefender(head))
            ? "CR 508.5: this event does not identify a defending player." : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == ThatPermanentsController) return;
        if (words != EventCount && MillInstructionGame.Read(words)!.Targets) MillInstructionGame.Aim(game, you);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        MillInstructionGame.Read(words)!.Watch(game, you, InstructionGame.Opponent(game, you));

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) =>
        words == EventCount ? WatchCount(game, you, source, head)
            // The untapped permanent is an opponent's, so its controller is not "you".
            : words == ThatPermanentsController ? MillInstructionGame.Read("that player mills a card")!
                .Watch(game, you, game.Players.Last(seat => seat != you))
            : MillInstructionGame.Read(words)!.Watch(game, you,
                at is ObjectAttackEventGame && words.StartsWith("defending player ", StringComparison.Ordinal)
                    ? ObjectAttackEventGame.Defends(game, you, head) : MillInstructionGame.EventRecipient(game, you, head));

    private static Action<int> WatchCount(TestGame game, Player you, Permanent source, string head)
    {
        var recipient = MillInstructionGame.EventRecipient(game, you, head);
        var amount = HitDamage(game, source);
        var before = game.Players.Select(seat => (seat, count: seat.Zones.Library.GetCards().Count())).ToArray();
        return times =>
        {
            foreach (var (seat, count) in before)
                Xunit.Assert.Equal(count - (times > 0 && seat == recipient ? amount : 0), seat.Zones.Library.GetCards().Count());
        };
    }
}
