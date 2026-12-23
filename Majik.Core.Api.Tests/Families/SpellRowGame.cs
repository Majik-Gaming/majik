using System.Collections.Immutable;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of one row of <see cref="InstructionSpellFamily"/>, found by reflection as the row is, so a new row
/// brings its games in files of its own: this class for the family's proof and its per-card sweep, and a test class with the
/// row's <see cref="ProvesFamilyAttribute"/> cells.</summary>
internal abstract class SpellRowGame
{
    private static readonly ImmutableDictionary<string, SpellRowGame> Games = typeof(SpellRowGame).Assembly.GetTypes()
        .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsSubclassOf(typeof(SpellRowGame)))
        .Select(type => (SpellRowGame)Activator.CreateInstance(type, nonPublic: true)!)
        .ToImmutableDictionary(game => game.Row, StringComparer.Ordinal);

    internal static IEnumerable<string> Rows => Games.Keys;

    internal static SpellRowGame For(string row) => Games.GetValueOrDefault(row)
        ?? throw new InvalidOperationException($"The spell instruction row {row} has no games.");

    /// <summary>The id of the row.</summary>
    internal abstract string Row { get; }

    /// <summary>A spell with only this instruction is cast and resolved; with none when <paramref name="spell"/> is null.</summary>
    internal abstract Task PlaySpell(SpellDef? spell, Scene scene);

    internal abstract void Check(Snapshot before, Snapshot after);

    /// <summary>Words near the row's that are not its reading.</summary>
    internal abstract IEnumerable<string> OtherWords { get; }

    /// <summary>A card of the pool played in the seating a scenario says.</summary>
    internal abstract Task PlayCard(string name, Variant variant, int seats = 2);
}
