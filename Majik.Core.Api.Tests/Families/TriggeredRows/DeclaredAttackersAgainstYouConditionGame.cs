using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The condition is played in the declaration games, which give it the creatures the upkeep fixture cannot.</summary>
internal sealed class DeclaredAttackersAgainstYouConditionGame : TriggerConditionGame
{
    internal override string Id => "declared-attackers-against-you";
    internal override IReadOnlyList<string> Texts => [OpponentAttackThresholdInAGameTests.If[3..]];
    internal override bool HasDedicatedGame => true;

    internal static int Minimum(string words)
    {
        const string rest = " or more of those creatures are attacking you and/or planeswalkers you control";
        return words.EndsWith(rest, StringComparison.Ordinal)
            ? Array.IndexOf(new[] { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" },
                words[..^rest.Length])
            : 0;
    }

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("The declaration must supply the original attackers.");
}
