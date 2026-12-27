using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"create a token that's a copy of ..." (CR 608.2h, 707.2): the source, the permanent that entered or a target.
/// Every copy is a token of "you" with the original's name, size and abilities, and no other player gets one.</summary>
internal sealed class TokenCopyInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Spares = 4;

    internal override string Id => "token-copy";

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        if (at.CopyEntersAgain(head) is { } repeats) return repeats;
        if (words.EndsWith("of it", StringComparison.Ordinal) && at is not WatchedEntryEventGame)
        {
            if (!at.ItNamesSource) return "CR 603.2, 707.2: the event does not name the object to copy as 'it'.";
            if (at is SelfDeathEventGame) return "CR 400.7, 707.2: the departed-source 'it' wording has no copy proof.";
        }
        return words.EndsWith("of that creature", StringComparison.Ordinal) && at is not WatchedEntryEventGame
            ? "CR 603.2, 707.2: the object to copy must be a single entrant." : null;
    }

    internal override IReadOnlyList<string> Words =>
    [
        "create a token that's a copy of this creature", "you may create a token that's a copy of this creature",
        "create two tokens that are copies of it", "create a token that's a copy of that creature",
        "create a token that's a copy of target creature you control",
        "create a token that's a copy of target creature you control, except it isn't legendary",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!words.Contains("target ", StringComparison.Ordinal)) return;
        for (var i = 0; i < Spares; i++) game.Script(you).QueueTargets([TriggerEventGame.Creature(game, you)]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var entry = source.Zone == ZoneType.Battlefield;
        var each = Number(words);
        var original = source.Name;
        Permanent[] Tokens(Player seat) => [.. seat.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken)];
        var before = game.Players.SelectMany(Tokens).ToHashSet();
        return times =>
        {
            var made = game.Players.SelectMany(Tokens).Where(token => !before.Contains(token)).ToArray();
            Assert.All(made, token => Assert.Same(you, token.Controller));
            Assert.All(made, token => Assert.DoesNotContain(Majik.Core.Cards.Types.CardSupertype.Legendary, token.Supertypes));
            if (times == 0) Assert.Empty(made);
            else
            {
                Assert.NotEmpty(made);
                Assert.All(made, token => Assert.Contains(token.Name, new[] { original, "Fixture Grunt" }));
                // A copy of the source has the ability itself (CR 707.2): after it is made, later events trigger it too.
                Assert.True(made.Length >= times * each, $"{made.Length} tokens for {times} triggers");
                if (made.All(token => token.Name == "Fixture Grunt")) Assert.Equal(times * each, made.Length);
            }
        };
    }
}
