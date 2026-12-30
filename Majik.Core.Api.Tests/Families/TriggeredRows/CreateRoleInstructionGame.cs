using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A Role token created attached to the creature the words name (CR 111.10, 303.7).</summary>
internal sealed class CreateRoleInstructionGame : TriggerInstructionGame
{
    internal override string Id => "create-role";

    internal override IReadOnlyList<string> Words =>
    [
        "create a Cursed Role token attached to it",
        "create a Royal Role token attached to another target creature you control",
        "create a Young Hero Role token attached to up to one target creature you control",
    ];

    /// <summary>The events that supply a battlefield creature for "it". The attached damage rows supply the attachment
    /// as the source and use its bearer only to match the hit (CR 301.5f, 303.4m).</summary>
    private static readonly string[] NamesACreature =
    [
        "becomes-tapped", "each-step", "enters-or-watched", "entry", "first-attack", "self-attack",
        "self-attack-with-another-bearer",
        "self-cast", "self-combat-damage", "self-entry", "self-entry-or-attack", "self-evolves", "your-first-main-phase",
    ];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.EndsWith("attached to it", StringComparison.Ordinal) && !NamesACreature.Contains(at.Id)
            ? "CR 303.4i: the event leaves no one creature on the battlefield that \"it\" is." : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!words.Contains("target ", StringComparison.Ordinal)) return;
        var host = TriggerEventGame.Creature(game, you);
        game.Script(you).OtherTargets = _ => [host];
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var role = words.Contains("Cursed", StringComparison.Ordinal) ? "Cursed"
            : words.Contains("Royal", StringComparison.Ordinal) ? "Royal" : "Young Hero";
        var moves = game.Record<CardMovedEvent>();
        return times =>
        {
            var made = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == role)
                .Select(move => (Permanent)move.Card).ToArray();
            Assert.Equal(times, made.Length);
            Assert.All(made, token => Assert.Same(you, token.Owner));
            // Of one player's Roles on a creature, the newest stays (CR 704.5z).
            Assert.All(made.Where(token => token.Zone == ZoneType.Battlefield), token => Assert.NotNull(token.AttachedTo));
        };
    }
}
