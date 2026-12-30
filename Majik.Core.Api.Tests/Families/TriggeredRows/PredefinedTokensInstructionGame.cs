using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PredefinedTokensInstructionGame : TriggerInstructionGame
{
    internal override string Id => "predefined-tokens";

    internal override bool MakesDamageCountedTokens(string words) =>
        words.StartsWith("create that many ", StringComparison.Ordinal);

    internal override bool IsControllerOnlyInstruction(string words) => PredefinedTokenWords.Read(words) is not null;

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        MakesDamageCountedTokens(words) ? at.NoCombatDamageAmount(head)
            : at is WatchedEntryEventGame ? WatchedEntryEventGame.TokenEntersAgain(head) : null;

    internal override IReadOnlyList<string> Words =>
        ["create a Treasure token", "you create a Treasure token", "create a Food token", "create two Food tokens", "investigate",
            "create that many Treasure tokens", "create that many tapped Treasure tokens", "create that many Blood tokens"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var multiplier = TokenAndCounterMultiplier(you);
        if (PredefinedTokenWords.Read(words) is { } fixedTokens) return fixedTokens.Watch(game, you, multiplier);
        var name = words.Contains("Treasure", StringComparison.Ordinal) ? "Treasure Token" : "Blood Token";
        var tapped = words.Contains(" tapped ", StringComparison.Ordinal);
        var eventAmount = words.StartsWith("create that many ", StringComparison.Ordinal);
        IEnumerable<Permanent> Tokens(Player seat) =>
            seat.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.Name == name);
        var before = game.Players.SelectMany(Tokens).ToHashSet();
        var amount = eventAmount ? HitDamage(game, source) : Number(words);
        return times =>
        {
            foreach (var seat in game.Players)
            {
                var created = Tokens(seat).Where(token => !before.Contains(token)).ToArray();
                Assert.Equal(seat == you ? (eventAmount ? amount : times * amount) * multiplier : 0, created.Length);
                Assert.All(created, token => Assert.Equal(tapped, token.IsTapped));
            }
        };
    }
}
