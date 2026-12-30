using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A Role token created attached to a creature (CR 111.10, 303.7, 704.5z): a target, or the source ("it").</summary>
internal abstract partial class CreateRoleEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, IReadOnlyList<CardMovedEvent>> _moves = [];
    private sealed record Position(int Count);
    private readonly ConditionalWeakTable<Snapshot, Position> _positions = [];
    private readonly ConditionalWeakTable<Permanent, CardMovedEvent> _made = [];

    [GeneratedRegex(@"^create a (?<role>[A-Z][A-Za-z ]+?) Role token attached to (?<subject>it|(?:up to one other |another )?target creature you control)$")]
    private static partial Regex Words();

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Words().Match(effect) is { Success: true } words && (words.Groups["subject"].Value != "it") == Aims
            ? new(trigger, Aims ? words.Groups["subject"].Value : "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        _moves.AddOrUpdate(game, game.Record<CardMovedEvent>());

    internal override void Observe(TestGame game, Snapshot seats) =>
        _positions.Add(seats, new(_moves.TryGetValue(game, out var moves) ? moves.Count : 0));

    internal override bool ChangesUnnamed(Permanent permanent) => _made.TryGetValue(permanent, out _);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var role = Words().Match(words.OwnWords!).Groups["role"].Value;
        Assert.True(_moves.TryGetValue(game, out var moves));
        Assert.True(_positions.TryGetValue(was, out var before));
        Assert.True(_positions.TryGetValue(now, out var after));
        var made = moves!.Skip(before!.Count).Take(after!.Count - before.Count)
            .Where(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == role)
            .ToArray();
        // "Attached to it" with the source gone creates nothing (CR 303.4i); a token doubler makes two (CR 614.1a).
        var expected = !Aims && named.Count == 0 ? 0 : firings * (words.Doubler == you ? 2 : 1);
        Assert.Equal(expected, made.Length);
        foreach (var move in made) _made.AddOrUpdate((Permanent)move.Card, move);
        // Of one player's Roles on the creature the newest stays (CR 704.5z), and a Wicked one that goes drains.
        var drained = role == "Wicked" && made.Length > 0 ? made.Length - 1 : 0;
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            Assert.Equal(was[seat].Life - (game.Players[seat] == you ? 0 : drained), now[seat].Life);
        }
        if (expected == 0) return;
        var host = Assert.Single(named);
        var worn = Assert.Single(host.Attachments, attached => attached.Name == role);
        Assert.Same(you, worn.Controller);
    }
}

internal sealed class AimedCreateRoleEffectGame : CreateRoleEffectGame
{
    internal override string Id => "create-role";

    internal override (string Trigger, string Effect) Example => ("Whenever you cast an instant or sorcery spell",
        "create a Sorcerer Role token attached to up to one other target creature you control");

    internal override bool Aims => true;
}

internal sealed class UnaimedCreateRoleEffectGame : CreateRoleEffectGame
{
    internal override string Id => "create-role-self";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", "create a Sorcerer Role token attached to it");
}
