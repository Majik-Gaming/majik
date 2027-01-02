using Majik.Core.Cards;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Services;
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
    private const string YourLand = "Whenever a land you control enters";
    private const string YourEnchantment = "Whenever an enchantment you control enters";
    private const string AnotherHuman = "Whenever another Human you control enters";
    internal const string AnotherDinosaur = "Whenever another Dinosaur you control enters";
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
        head is AnotherDemon or AnotherHuman or AnotherDinosaur or YourToken or TokenBatch or YourLand or YourEnchantment
            or BaseSizeTriggerInAGameTests.ColorlessEntry || base.PlaysPrintedHead(head);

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
        Action? beforeResolution, int expected = 2)
    {
        var actor = Actor(game, you, head);
        var other = actor == you ? game.Players.First(seat => seat != you) : you;
        const string nontoken = "Whenever another nontoken ";
        const string controlled = " you control enters";
        var subtype = head.StartsWith(nontoken, StringComparison.Ordinal) && head.EndsWith(controlled, StringComparison.Ordinal)
            && Enum.TryParse<CardSubtype>(head[nontoken.Length..^controlled.Length], out var kind) ? kind : (CardSubtype?)null;
        if (subtype is { } excluded)
        {
            CheckOwnEntry(game, you, source, head);
            using var scope = game.Game.EnterScope();
            var pending = game.Services.Triggers.PendingCount;
            await TokenFactory.CreateOnBattlefieldAsync(new TokenFactory.TokenSpec(1, 4, [excluded]), actor,
                ResolutionContext.For(actor, null, game.Context(actor), chosenTargets: null));
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(pending), firing => firing.Source == source);
        }
        var happened = watch();
        if (head == AnotherHuman) CheckOwnEntry(game, you, source, head);
        if (head is AnotherHuman or AnotherDinosaur or BaseSizeTriggerInAGameTests.ColorlessEntry)
        {
            var pending = game.Services.Triggers.PendingCount;
            await game.EnterAsync(actor, "Grizzly Bears");
            await game.EnterAsync(other, Match(other));
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(pending), firing => firing.Source == source);
        }
        if (head is YourLand or YourEnchantment)
        {
            var lands = head == YourLand;
            Card Matching(Player player) => lands ? (Card)game.Game.CreateCard(player, "Forest")
                : (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Enchantment", "").Build(), player);
            // CR 603.6a: the other side's enters first and alone, so words that name that side fire here and now.
            var alone = game.Services.Triggers.PendingCount;
            await game.EnterAsync(other, Matching(other));
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(alone), firing => firing.Source == source);
            if (!lands) await game.EnterAsync(actor, "Forest");
            var entrants = Enumerable.Range(0, 2).Select(_ => game.Place(actor, Matching(actor), ZoneType.Hand));
            await ZoneService.PutOntoBattlefieldAsync(
                [.. entrants.Select(entrant => new ZoneMove(entrant, ZoneType.Battlefield, actor))],
                ResolutionContext.For(actor, null, game.Context(actor), chosenTargets: null), game.Services.Zones);
            beforeResolution?.Invoke();
            await game.ResolveAsync();
            happened(expected);
            return;
        }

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
                    var held = game.Place(player, Match(player), ZoneType.Hand);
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
        happened(expected);

        Card Match(Player player)
        {
            var watched = head switch
            {
                AnotherDemon => CardSubtype.Demon,
                AnotherHuman => CardSubtype.Human,
                AnotherDinosaur => CardSubtype.Dinosaur,
                _ => subtype,
            };
            var fixture = CardDefinition.Creature("Fixture Grunt", "", 1, 4);
            if (watched is { } kind) fixture.WithSubtype(kind);
            return (Card)DefinitionBuild.Build(fixture.Build(), player);
        }
    }
}
