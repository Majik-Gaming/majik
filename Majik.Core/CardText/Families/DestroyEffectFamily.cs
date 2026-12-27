using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "destroy target creature", "destroy up to two target creatures. They can't be regenerated" (CR 701.8a, 701.19c): the
/// chosen targets are destroyed together. The sentence about regeneration belongs to this instruction and agrees with its
/// targets in number. "destroy all artifacts" and "destroy each ..." name a group without targets
/// (<see cref="AffectedGroupFamily.ReadInstructionGroup"/>), picked as the instruction is done (CR 608.2c, 608.2h); the
/// sentence about regeneration is read after "all" only.
/// </summary>
public sealed class DestroyEffectFamily : INodeFamily<EffectDef.Destroy>
{
    private const string Verb = "destroy ";
    private const string One = ". It can't be regenerated";
    private const string Many = ". They can't be regenerated";

    public string Id => "effect.destroy";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Destroy);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 608.2b", "CR 608.2c", "CR 603.10a", "CR 701.8", "CR 701.19c", "CR 702.12b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809445",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Destroy? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        var targets = text[Verb.Length..];
        var rider = targets.EndsWith(One, StringComparison.Ordinal) ? One
            : targets.EndsWith(Many, StringComparison.Ordinal) ? Many : "";
        if (RemovalPhrase.NamesAGroup(targets))
        {
            if (rider == One || rider == Many && !targets.StartsWith("all ", StringComparison.Ordinal)) return null;
            return AffectedGroupFamily.ReadInstructionGroup(targets[..^rider.Length], phrase.Card) is { } group
                ? new EffectDef.Destroy(group) { CantBeRegenerated = rider.Length > 0 }
                : null;
        }

        var mark = grammar.Targets.Count;
        if (RemovalPhrase.Read(phrase, targets[..^rider.Length], grammar, exactX: true) is not { } who
            || rider.Length > 0 && grammar.Targets[mark].Max > 1 != (rider == Many)) return null;
        return new EffectDef.Destroy(who) { CantBeRegenerated = rider.Length > 0 };
    }

    public string Render(EffectDef.Destroy node, IRenderer renderer)
    {
        if (node.Who is Affected.Each group)
        {
            var words = RemovalPhrase.WriteGroup(group);
            if (node.CantBeRegenerated && group.Distributive)
                throw new InvalidOperationException("The sentence about regeneration is read after \"all\" only.");
            return Verb + words + (node.CantBeRegenerated ? Many : "");
        }

        var (targets, several) = RemovalPhrase.Write(node.Who, renderer);
        return Verb + targets + (node.CantBeRegenerated ? several ? Many : One : "");
    }
}
