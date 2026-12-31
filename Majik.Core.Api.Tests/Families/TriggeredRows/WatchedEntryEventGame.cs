using Majik.Core.Cards;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedEntryEventGame : TriggerEventGame
{
    internal const string SelfOrAnother = "Whenever this creature or another creature you control enters";
    internal const string AnotherDemon = "Whenever another Demon you control enters";
    private const string YourToken = "Whenever a token you control enters";
    internal const string TokenBatch = "Whenever one or more tokens you control enter";

    internal override string Id => "entry";

    internal override string? CopyEntersAgain(string head) =>
        head.StartsWith("Whenever this creature or another ", StringComparison.Ordinal)
            ? "CR 603.6a, 707.2: a new copy watches its own entry." : TokenEntersAgain(head);

    internal static string? TokenEntersAgain(string head) =>
        head.Contains("nontoken", StringComparison.Ordinal) ? null
            : "CR 104.4b, 603.6a: a new creature token could be another watched entry.";

    internal override IReadOnlyList<string> Heads => [
        "Whenever another creature you control enters", "Whenever a creature an opponent controls enters",
        "Whenever another nontoken creature you control enters", SelfOrAnother, "When another creature you control enters",
    ];

    internal override bool PlaysPrintedHead(string head) =>
        head is AnotherDemon or YourToken or TokenBatch || base.PlaysPrintedHead(head);

    internal static void CheckOwnEntry(TestGame game, Player you, Permanent source, string head)
    {
        // CR 603.6a: a qualifying permanent with "another" excludes its own entry.
        if (head.StartsWith("Whenever another ", StringComparison.Ordinal) && source.IsPresentOnBattlefield && !source.IsToken)
        {
            var pending = game.Services.Triggers.PendingCount;
            game.Leave(source, ZoneType.Exile);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, you);
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(pending), firing => firing.Source == source);
        }
    }

    // Two creatures of the side the words name enter, and one of the other side (CR 603.6a).
    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        Cause(game, you, source, head, watch, beforeResolution: null);

    internal async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch,
        Action? beforeResolution)
    {
        var happened = watch();
        var actor = Actor(game, you, head);
        var other = actor == you ? game.Players.First(seat => seat != you) : you;
        foreach (var player in new[] { actor, actor, other })
        {
            using (game.Game.EnterScope())
            {
                if (head == TokenBatch)
                    TokenFactory.CreatePredefined(PredefinedToken.Treasure, player, count: 2, zones: game.Services.Zones);
                else if (head == YourToken)
                    await TokenFactory.CreateOnBattlefieldAsync(new TokenFactory.TokenSpec(1, 4, [CardSubtype.Soldier]), player,
                        ResolutionContext.For(player, null, game.Context(player), chosenTargets: null));
                else
                {
                    var held = head == AnotherDemon ? game.Place(player, DefinitionBuild.Build(
                        CardDefinition.Creature("Fixture Demon", "", 1, 4).WithSubtype(CardSubtype.Demon).Build(), player), ZoneType.Hand)
                        : Creature(game, player, ZoneType.Hand);
                    game.Services.Zones.MoveCard(held, ZoneType.Hand, ZoneType.Battlefield, player);
                }
            }
            if (beforeResolution is null) await game.ResolveAsync();
        }

        if (beforeResolution is not null)
        {
            beforeResolution();
            await game.ResolveAsync();
        }
        happened(2);
    }
}
