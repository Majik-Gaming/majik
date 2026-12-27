using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class EachPlayerCreatureTokensInstructionGame : TriggerInstructionGame
{
    private const string Plant = "each player creates a 1/1 green Plant creature token";
    private const string Goblins = "each player creates two 1/1 red Goblin creature tokens with \"This token can't block.\"";

    internal override string Id => "each-player-creature-tokens";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is WatchedEntryEventGame ? WatchedEntryEventGame.TokenEntersAgain(head) : null;

    internal override IReadOnlyList<string> Words => [Plant, Goblins];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var goblins = words == Goblins;
        var before = game.Players.SelectMany(p => p.Zones.Battlefield.CardsView).ToHashSet();
        return times =>
        {
            foreach (var seat in game.Players)
            {
                var made = seat.Zones.Battlefield.CardsView.OfType<Creature>().Where(c => c.IsToken && !before.Contains(c)).ToArray();
                Assert.Equal(times * (goblins ? 2 : 1), made.Length);
                Assert.All(made, token =>
                {
                    Assert.Same(seat, token.Owner);
                    Assert.Same(seat, token.Controller);
                    Assert.Equal(goblins ? "Goblin Token" : "Plant Token", token.Name);
                    Assert.Equal((1, 1), (token.Power, token.Toughness));
                    Assert.Equal(goblins ? ManaColor.Red : ManaColor.Green, Assert.Single(token.GetEffectiveColors()));
                    Assert.Equal(goblins, CombatAbilities.HasCantBlock(token));
                });
            }
        };
    }
}
