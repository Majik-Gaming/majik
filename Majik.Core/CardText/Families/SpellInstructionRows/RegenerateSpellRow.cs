using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Regenerate target creature.": a regeneration shield for this turn on the chosen permanent, or on each creature
/// you control as the spell resolves (CR 608.2b, 611.2c, 701.19a, 614.8).</summary>
internal sealed class RegenerateSpellRow : ListedSpellRow
{
    private const string EachYouControl = "regenerate each creature you control";

    private static readonly IReadOnlyList<Instruction> List =
    [
        Target("target creature"),
        Target("target permanent"),
        new(EachYouControl, null, EachOf(EachYouControl)),
    ];

    private static Instruction Target(string phrase) => new($"regenerate {phrase}", Phrased(phrase),
        static slot => new EffectDef.Regenerate(new Affected.Target(slot)));

    private static Func<int, EffectDef> EachOf(string words)
    {
        var effect = new RegenerateEffectFamily().Read(new Phrase("R" + words[1..]), Grammar.Engine.Start())
            ?? throw new InvalidOperationException($"'{words}' is not read.");
        return _ => effect;
    }

    private protected override IReadOnlyList<Instruction> Instructions => List;

    internal override string Id => "regenerate";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Regenerate ", StringComparison.Ordinal);
}
