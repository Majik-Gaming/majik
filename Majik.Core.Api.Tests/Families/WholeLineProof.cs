using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The test side of a whole-line family (line-shape proof design 4.5, 7.4): what <see cref="INodeProof{TNode}"/> needs for a
/// <see cref="LineReading"/>. The pool readings are the whole pool's, and every field of the record is mutated: a family's
/// own parameters (<see cref="ParameterMutations"/>) and, here, <c>Family</c>, <c>Self</c> and <c>Rest</c>. Each case
/// first renders its reading back and reads it again, so a mutant of a field the family ignores is refused without a game
/// (4.2: a word the node does not carry cannot be rendered). A family proved here is registered
/// <see cref="ProofForm.Scenarios"/>; its <c>ControlChange</c>, <c>ThreeSeats</c> and <c>Copy</c> cells are
/// <see cref="Sweep"/>s of its per-card games, one for each partition.
/// </summary>
/// <typeparam name="TFamily">The whole-line family. Its test class is marked <see cref="PlaysFamilyAttribute"/>.</typeparam>
public abstract class WholeLineProof<TFamily> : INodeProof<LineReading>
    where TFamily : WholeLineFamily, new()
{
    private static readonly Lazy<IReadOnlyList<LineReading>> Printed = new(() => ReadThePool(new TFamily()));

    protected TFamily Family { get; } = new();

    public string FamilyId => Family.Id;

    public virtual IEnumerable<LineReading> PoolReadings => Printed.Value;

    public IEnumerable<LineReading> PrintedReadings => Printed.Value;

    /// <summary>The partition of a reading (<see cref="FamilyInfo.Partitions"/>); <c>""</c> for a family with one.</summary>
    public virtual string PartitionOf(LineReading node) => "";

    /// <summary>A card of the kind the family reads the line on: the reading's render is read back from it.</summary>
    protected abstract CardEntity Host(LineReading node);

    // The fixture's only proved spell paragraph is on the named half of a fused card.
    private static CardEntity FusedFaceHost(string label, string rendered, string cost) => new()
    {
        Name = $"{label} // Other Half",
        Layout = "split",
        TypeLine = "Instant // Sorcery",
        ScryfallKeywords = ["Fuse"],
        Faces =
        [
            new(label, cost, "Instant", rendered[(label.Length + 2)..] + "\nFuse"),
            new("Other Half", "{R}", "Sorcery", "Fuse"),
        ],
    };

    /// <summary>The scene the reading is played in: two seats and no commanders, unless the family reads more of the game.</summary>
    public virtual Scene NewScene() => new();

    public abstract void Arrange(LineReading node, Scene scene);

    public Task Play(LineReading node, Scene scene)
    {
        var line = Family.TryRender(node);
        if (line is not null && node.Equals(Reread(node, line))) return PlayReading(node, scene, omitLine: false);

        throw new NotSupportedException($"{Family.Id} cannot render {node} back: the line it prints as ({line ?? "none"}) is not read as it.");
    }

    protected LineReading? Reread(LineReading node, string rendered)
    {
        var host = Host(node);
        if (node is { FuseFace: true, Rest: { } face })
            host = FusedFaceHost(face, rendered, host.Faces.FirstOrDefault()?.ManaCost ?? host.ManaCost ?? "{1}");
        if (host.OracleText is null && host.Faces.Count == 0)
            host = new CardEntity { Name = host.Name, TypeLine = host.TypeLine, OracleText = rendered, Layout = host.Layout };
        // The fixture supplies the actual spelling and face of a rendered self-reference.
        var matches = PrintedLines.Of(host).Where(line => LineText.Prints(rendered, line.RecordText, host))
            .Select(line => Family.Read(host, line)).OfType<LineReading>().Distinct().Take(2).ToArray();
        return matches is [var reading] ? reading : null;
    }

    /// <summary>The reading applied in the smallest frame that holds it.</summary>
    protected abstract Task PlayReading(LineReading node, Scene scene, bool omitLine);

    public Func<LineReading, Scene, Task> PlayWithoutLine => (node, scene) => PlayReading(node, scene, omitLine: true);

    public abstract void Check(LineReading node, Scene scene, Snapshot before, Snapshot after);

    public IEnumerable<LineReading> Mutations(LineReading node) => ParameterMutations(node).Concat(OtherMutations(node));

    /// <summary>The same reading with one value of its parameters changed.</summary>
    protected abstract IEnumerable<LineReading> ParameterMutations(LineReading node);

    // One mutant for each field beside the parameters, whether or not the family reads it (4.10).
    private IEnumerable<LineReading> OtherMutations(LineReading node)
    {
        var other = FamilyRegistry.LineFamilies.First(f => f.Name != node.Family && !Family.CitationNames.Contains(f.Name)).Name;
        yield return node with { Family = other };
        yield return node with { Self = node.Self is null ? WholeLineFamily.OwnName : null };
        yield return node with { Rest = node.Rest is null ? "x" : null };
        if (node.FuseFace) yield return node with { FuseFace = false };
    }

    /// <summary>The cards of the family's per-card games with a line whose reading is in <paramref name="partition"/>.</summary>
    public IReadOnlyList<string> CardsIn(string partition) =>
        [.. Family.All().Where(l => PartitionOf(l.Reading) == partition && !Family.NotYet().ContainsKey(l.Card))
            .Select(l => l.Card).Distinct()];

    /// <summary>One generated scenario of one partition: the per-card game of every card of the partition, seated as
    /// <paramref name="variant"/> says.</summary>
    public Task<bool> Sweep(string partition, Variant variant, Func<string, Variant, Task> play, ITestOutputHelper output,
        Func<string, Variant, Task>? playWithoutLine = null) =>
        ScenarioSweep.Run($"{Family.Name} \"{partition}\"", CardsIn(partition), variant, play, output, playWithoutLine);

    private static IReadOnlyList<LineReading> ReadThePool(TFamily family) =>
    [
        .. FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => family.Read(c.Card, l)))
            .OfType<LineReading>()
            .Distinct()
            .OrderBy(r => r.Parameters, StringComparer.Ordinal).ThenBy(r => r.Family, StringComparer.Ordinal)
            .ThenBy(r => r.Self, StringComparer.Ordinal).ThenBy(r => r.Rest, StringComparer.Ordinal),
    ];
}
