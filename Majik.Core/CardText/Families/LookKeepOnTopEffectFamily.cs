using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Look at the top cards of your library, keep at most one of them on top and exile the rest
/// (CR 608.2c, 701.20e).</summary>
public sealed class LookKeepOnTopEffectFamily : INodeFamily<EffectDef.LookAndDistribute>
{
    private const string Start = "look at the top ";
    private const string Rest =
        " of your library. You may put one of those cards back on top of your library. Exile the rest";

    public string Id => "effect.look-keep-on-top";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.LookAndDistribute);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 401.2", "CR 608.2c", "CR 701.20e"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693457",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.LookAndDistribute? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        return text.StartsWith(Start, StringComparison.Ordinal) && text.EndsWith(Rest, StringComparison.Ordinal)
            && text.Length > Start.Length + Rest.Length
            && CardCount.Read(text.AsSpan(Start.Length, text.Length - Start.Length - Rest.Length), extended: true)
                is { } count && count > 1
            ? Shape(count) : null;
    }

    public string Render(EffectDef.LookAndDistribute node, IRenderer renderer) =>
        CardCount.Words(node.Count, extended: true) is { } words && node == Shape(node.Count)
            ? Start + words + Rest
            : throw new InvalidOperationException($"{Id} does not print this look.");

    private static EffectDef.LookAndDistribute Shape(int count) =>
        new(count, Seq.Of(EffectDef.LookDestination.Top)) { Remainder = EffectDef.LookRemainder.Exile, MayDecline = true };
}
