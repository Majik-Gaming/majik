using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Discards together give one firing per player with the cards that player lost from hand (CR 603.2c, 701.9a).</summary>
internal sealed class PlayerDiscardsEventGame : TriggerEventGame
{
    internal const string YouDiscard = "Whenever you discard one or more cards";
    internal const string OpponentDiscards = "Whenever an opponent discards one or more cards";
    internal const string AnyoneDiscards = "Whenever a player discards one or more cards";
    internal const string AcrossPlayers = "Whenever one or more players discard one or more cards";
    internal const int BatchSize = 2;

    internal override string Id => "player-discards";
    internal override IReadOnlyList<string> Heads => [YouDiscard, OpponentDiscards, AnyoneDiscards, AcrossPlayers];
    internal override bool NamesPlayer(string head) => head is OpponentDiscards or AnyoneDiscards;

    internal static void Discard(TestGame game, Player player, int count)
    {
        var cards = Enumerable.Range(0, count).Select(_ => game.Place(player, "Forest", ZoneType.Hand)).ToArray();
        using var scope = game.Game.EnterScope();
        Assert.Equal(count, DiscardChoice.Together(cards));
    }

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        Play(game, you, source, head, watch, limited: false);

    internal static async Task Play(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch, bool limited)
    {
        var opponent = game.Players.Last(player => player != you);
        var discarder = head == YouDiscard ? you : opponent;
        var mark = game.Services.Triggers.PendingCount;
        if (head == AcrossPlayers)
        {
            var own = game.Place(you, "Forest", ZoneType.Hand);
            var other = game.Place(opponent, "Forest", ZoneType.Hand);
            using var scope = game.Game.EnterScope();
            Assert.Equal(BatchSize, DiscardChoice.Together([own, other]));
        }
        else
        {
            if (head != AnyoneDiscards) Discard(game, discarder == you ? opponent : you, 1);
            Discard(game, discarder, BatchSize);
        }
        if (limited) Discard(game, discarder, 1);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(mark),
            ability => ability.Source == source));
        if (head == AcrossPlayers) Assert.Null(firing.TriggeringPlayer);
        else Assert.Same(discarder, firing.TriggeringPlayer);
        Assert.Equal(BatchSize, firing.TriggeringAmount);
        // The product checks what one firing does. A resolving instruction can cause a fresh discard, which is a
        // separate firing. Remove the printed ability after this one triggers so it can resolve independently (CR 113.7a).
        using (game.Game.EnterScope()) game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source));
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }
}
