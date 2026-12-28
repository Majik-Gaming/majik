using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 111.3, 603.10a, 608.2h. The words fix one batch at resolution, with the printed body and entry state.</summary>
internal sealed class DeathTokenBatchEffectGame : TriggeredEffectGame
{
    private const string Prefix = "create X ";
    private const string Tapped = "tapped ";
    private const string Restriction = " \"This token can't block,\"";
    private const string Graveyard = "the number of creature cards in your graveyard";
    private const string Counters = "the number of +1/+1 counters on ";

    internal override string Id => "death-token-batch";
    internal override (string Trigger, string Effect) Example => ("When ~ dies", DeathTokenBatchInAGameTests.TribbleWords);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger is "When ~ dies" or "When ~ is put into a graveyard from the battlefield" && ReadBatch(effect) is { } batch
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, DeathTokenBatch = batch } : null;

    internal static DeathTokenBatchEvidence? ReadBatch(string effect)
    {
        if (!effect.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        const string when = " where X is ";
        var at = effect.LastIndexOf(when, StringComparison.Ordinal);
        if (at <= Prefix.Length) return null;
        var count = effect[(at + when.Length)..];
        var counters = count.StartsWith(Counters, StringComparison.Ordinal)
            && count[Counters.Length..] is "this creature" or "~" or "it";
        if (!counters && count != Graveyard && count is not ("its power" or "this creature's power" or "~'s power")) return null;
        var body = effect[Prefix.Length..(effect[at - 1] == ',' ? at - 1 : at)];
        var tapped = body.StartsWith(Tapped, StringComparison.Ordinal);
        if (tapped) body = body[Tapped.Length..];
        var unable = body.EndsWith(Restriction, StringComparison.Ordinal);
        if (unable)
        {
            body = body[..^Restriction.Length];
            if (body.EndsWith(" with", StringComparison.Ordinal)) body = body[..^" with".Length];
            else if (body.EndsWith(" and", StringComparison.Ordinal)) body = body[..^" and".Length];
            else return null;
        }
        return TriggeredCreatureToken.Read("create two " + body) is { } token
            ? new(token, tapped, unable, count == Graveyard, counters) : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        if (words.DeathTokenBatch!.Counters && source() is { } bearer)
        {
            using var scope = game.Game.EnterScope();
            bearer.Counters.Add(CounterType.PlusOnePlusOne, 3);
        }

        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Graveyard, Departed: { } departed }
                && move.Card == source())
            {
                var batch = words.DeathTokenBatch!;
                batch.Measures.Add(batch.Counters ? departed.Status.Counters.Count(CounterType.PlusOnePlusOne)
                    : Math.Max(0, departed.Status.Power ?? 0));
            }
        });
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.DeathTokenBatch!.Before = Tokens(game).ToHashSet();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var batch = words.DeathTokenBatch!;
        SameSeats(was, now);
        var count = batch.Graveyard ? firings * GraveyardCreatures(you) : batch.Measures.TakeLast(firings).Sum();
        var entersTapped = game.Players.Any(player => player != you
            && player.Zones.Battlefield.CardsView.Any(card => card.Name == "Thalia, Heretic Cathar"));
        batch.Compare(you, Tokens(game).Where(token => !batch.Before.Contains(token)),
            count * (words.Doubler == you ? 2 : 1), entersTapped);
    }

    internal static int GraveyardCreatures(Player player) =>
        player.Zones.Graveyard.CardsView.Count(card => card.CardTypes.Contains(CardType.Creature));

    internal static IEnumerable<Permanent> Tokens(TestGame game) =>
        game.Players.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>()).Where(card => card.IsToken);
}

internal sealed record DeathTokenBatchEvidence(TriggeredCreatureToken Token, bool Tapped, bool CannotBlock, bool Graveyard, bool Counters)
{
    internal List<int> Measures { get; } = [];
    internal HashSet<Permanent> Before { get; set; } = [];

    internal void Compare(Player controller, IEnumerable<Permanent> tokens, int expected, bool entersTapped = false)
    {
        var made = tokens.ToArray();
        Token.Compare(controller, made, expected);
        Assert.All(made, token =>
        {
            Assert.Equal(Tapped || entersTapped, token.IsTapped);
            Assert.Equal(CannotBlock, CombatAbilities.HasCantBlock(token));
        });
    }
}

internal sealed partial record TriggeredWords
{
    internal DeathTokenBatchEvidence? DeathTokenBatch { get; init; }
}
