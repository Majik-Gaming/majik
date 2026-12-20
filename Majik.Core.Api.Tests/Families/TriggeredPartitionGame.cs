using System.Collections.Immutable;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal abstract class TriggeredPartitionGame : ITriggeredPartition
{
    private static readonly ImmutableDictionary<string, TriggeredPartitionGame> Games =
        TriggeredLinePartition.Discover<TriggeredPartitionGame>().ToImmutableDictionary(game => game.Id, StringComparer.Ordinal);

    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;
    internal virtual Task Play(TestGame game, TriggeredAbilityDef? frame) =>
        throw new InvalidOperationException($"{Id} requires the printed reading.");

    // The printed reading can differ from the applied frame during a mutation or line removal.
    internal virtual Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame) => Play(game, frame);
    internal abstract Task PlayCard(TestGame game, Table table, string card);
    internal abstract IEnumerable<string> Mutations(string line);

    internal virtual IEnumerable<LineReading> MutateReadings(LineReading original)
    {
        var line = original.Parameters[(Id.Length + 1)..];
        foreach (var changed in Mutations(line))
            yield return original with { Parameters = Id + ";" + changed };
    }

    internal static IEnumerable<string> PartitionIds => Games.Keys;
    internal static TriggeredPartitionGame? For(string partition) => Games.GetValueOrDefault(partition);

    internal static TheoryData<LineReading> Readings(string partition)
    {
        var proof = new TriggeredLineProof();
        var data = new TheoryData<LineReading>();
        foreach (var reading in ProofRunner.For(proof).Cases.Cast<LineReading>())
            if (proof.PartitionOf(reading) == partition) data.Add(reading);
        return data;
    }
}
