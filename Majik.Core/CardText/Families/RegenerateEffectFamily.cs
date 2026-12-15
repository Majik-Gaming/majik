using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Regenerate [subject]" (CR 701.19a, 614.8), with the subject any filter family reads: this creature, target creature,
/// enchanted creature, each creature you control. Its claims come through <see cref="RegenerateSelfFamily"/> until composed
/// lines are cited.</summary>
public sealed partial class RegenerateEffectFamily : INodeFamily<EffectDef.Regenerate>
{
    private const string Verb = "Regenerate ";
    private const string Creature = "this creature";

    [GeneratedRegex(@"^Regenerate (?<subject>.+)$")]
    private static partial Regex Printed();

    public string Id => "effect.regenerate";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Regenerate);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 400.7", "CR 614.8", "CR 701.19a"],
        Item = "Majik-Gaming/majik#5906",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Regenerate? Read(Phrase phrase, IGrammar grammar) =>
        Printed().Match(phrase.Text) is { Success: true } m
        && EffectPhrases.Subject(grammar, phrase, m.Groups["subject"].Value) is { } who
            ? new EffectDef.Regenerate(who is Affected.ThisObject { PrintedReference: { } reference } ? Self(reference) : who)
            : null;

    // The default self subject of regeneration has no spelling to store in a definition.
    internal static Affected.ThisObject Self(string reference) =>
        reference == Creature ? new Affected.ThisObject() : new Affected.ThisObject(reference);

    public string Render(EffectDef.Regenerate node, IRenderer renderer) =>
        Verb + (node.Who is Affected.ThisObject { PrintedReference: null } ? Creature : renderer.Render(NodeKind.Filter, node.Who));
}
