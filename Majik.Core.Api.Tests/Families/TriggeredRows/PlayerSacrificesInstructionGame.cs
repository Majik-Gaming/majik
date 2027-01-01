using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[who] sacrifices ... of their choice" (CR 603.2, 701.21a): the players the words name give that many each time
/// and nobody else gives anything. Each seat is given a card of the kind under a name no event's own game uses, chooses it
/// over whatever else would do, and only cards of that name are counted; a land stands for whoever aimed.</summary>
internal sealed class PlayerSacrificesInstructionGame : TriggerInstructionGame
{
    private const string Aimed = "that spell or ability's controller sacrifices a land of their choice";
    private const string Dealt = "that source's controller sacrifices that many Swamps of their choice";
    private const int Held = 8;

    internal override string Id => "player-sacrifices";

    internal override IReadOnlyList<string> Words =>
    [
        "each player sacrifices a Swamp of their choice", "each opponent sacrifices a Swamp of their choice",
        "each other player sacrifices two Swamps of their choice", "target player sacrifices a Swamp of their choice",
        "target opponent sacrifices a Swamp of their choice", "that player sacrifices a Swamp of their choice",
        "defending player sacrifices a Swamp of their choice", "its controller sacrifices a Swamp of their choice",
        "that creature's controller sacrifices a Swamp of their choice", Aimed, Dealt,
    ];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => words switch
    {
        Aimed => at is SelfBecomesTargetEventGame ? null : "CR 603.2: only a targeting event names the spell or ability's controller.",
        Dealt => at is DamageReceivedSelfEventGame ? null : "CR 603.2, 120.3: only damage dealt to it names a source's controller and an amount.",
        _ when words.StartsWith("that player ", StringComparison.Ordinal) => at.NoNamedPlayer(head),
        _ when words.StartsWith("defending player ", StringComparison.Ordinal) =>
            at is SelfAttackEventGame or AttachedAttackEventGame or ObjectAttackEventGame
            || at is BlockChangeEventGame && BlockChangeEventGame.NamesDefender(head)
                ? null : "CR 508.5: this event does not identify a defending player.",
        _ when OfTheObject(words) => at is WatchedEntryEventGame or WatchedDepartureEventGame
            ? null : "CR 608.2h: the instruction is proved for a permanent entering or leaving.",
        _ => null,
    };

    private static bool OfTheObject(string words) => words.StartsWith("its controller ", StringComparison.Ordinal)
        || words.StartsWith("that creature's controller ", StringComparison.Ordinal);

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var many = words.Contains(" two ", StringComparison.Ordinal) ? 2 : 1;
        foreach (var seat in game.Players)
            if (words == Aimed)
                for (var i = 0; i < 3; i++) game.Place(seat, "Plains");
            else
                SacrificeInstructionGame.Feed(game, seat, SacrificeInstructionGame.Fodder(words), Held, many);
        if (!words.StartsWith("target ", StringComparison.Ordinal)) return;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        words == Aimed ? Lands(game, InstructionGame.Opponent(game, you))
            : Given(game, you, words, InstructionGame.Opponent(game, you), words == Dealt ? HitDamage(game, source) : null);

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source, string head,
        string words)
    {
        if (words == Aimed)
            return head == SelfBecomesTargetEventGame.Friendly ? Lands(game, you) : Watch(game, you, source, words);
        if (words.StartsWith("defending player ", StringComparison.Ordinal) && at is ObjectAttackEventGame)
            return Given(game, you, words, ObjectAttackEventGame.Defends(game, you, head), null);
        // The controller of what entered or left is the side the head speaks of.
        return OfTheObject(words) ? Given(game, you, words, TriggerEventGame.Actor(game, you, head), null)
            : Watch(game, you, source, words);
    }

    // The fodder of every seat: the named ones give theirs each time, and nobody else gives any.
    private static Action<int> Given(TestGame game, Player you, string words, Player named, int? amount)
    {
        var kind = SacrificeInstructionGame.Fodder(words);
        var before = game.Players.Select(seat => (Seat: seat, Count: Count(seat, kind))).ToArray();
        var each = amount ?? (words.Contains(" two ", StringComparison.Ordinal) ? 2 : 1);
        bool Gives(Player seat) => words.StartsWith("each player ", StringComparison.Ordinal)
            || words.StartsWith("each o", StringComparison.Ordinal) && seat != you
            || !words.StartsWith("each ", StringComparison.Ordinal) && seat == named;
        return times => Assert.All(before, entry => Assert.Equal(
            Math.Max(0, entry.Count - (Gives(entry.Seat) ? times * each : 0)), Count(entry.Seat, kind)));
    }

    private static Action<int> Lands(TestGame game, Player aimer)
    {
        var before = game.Players.Select(seat => (Seat: seat, Count: Count(seat, null))).ToArray();
        return times => Assert.All(before, entry => Assert.Equal(
            entry.Count - (entry.Seat == aimer ? times : 0), Count(entry.Seat, null)));
    }

    private static int Count(Player seat, string? name) => seat.Zones.Battlefield.CardsView
        .Count(card => name is null ? ((Card)card).HasType(CardType.Land) : card.Name == name);
}
