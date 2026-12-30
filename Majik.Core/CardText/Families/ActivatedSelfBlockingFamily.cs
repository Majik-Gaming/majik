using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 602.1, 611.2a. The activated frame grants extra blocking capacity to its source.</summary>
public sealed class ActivatedSelfBlockingFamily : INodeFamily<EffectDef.BlockCapacityThisTurn>
{
    private const string Subject = "This creature";
    private const string Effect = " can block an additional creature this turn";

    public string Id => "effect.self-blocking-this-turn";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.BlockCapacityThisTurn);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 400.7", "CR 509.1a", "CR 611.2a"],
        Item = "Majik-Gaming/majik#5619",
        Form = ProofForm.PerCardGames,
    };

    internal static bool EndsWithEffect(string line) =>
        line.EndsWith(": " + Subject + Effect + ".", StringComparison.Ordinal);

    public EffectDef.BlockCapacityThisTurn? Read(Phrase phrase, IGrammar grammar) =>
        SliceInfo.Sentence(phrase.Text) == Subject + Effect ? new(new Affected.ThisObject(Subject), 1) : null;

    public string Render(EffectDef.BlockCapacityThisTurn node, IRenderer renderer) =>
        node is { Who: Affected.ThisObject { PrintedReference: Subject }, Additional: 1 }
            ? Subject + Effect : throw new InvalidOperationException("The family reads one additional block for this creature.");
}
