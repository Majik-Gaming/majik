using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>"At the beginning of your upkeep", "your draw step", "your end step" and "combat on your turn"
/// (CR 503.1a, 504.1, 507.2, 513.1, 603.2).</summary>
public sealed class YourStepTriggerFamily : INodeFamily<TriggerDef.YourStep>
{
    private const string Prefix = "At the beginning of ";

    private static readonly (string Words, StepStateType Step)[] Steps =
    [
        ("your upkeep", StepStateType.Upkeep),
        ("your draw step", StepStateType.Draw),
        ("your first main phase", StepStateType.PreCombatMain),
        ("your second main phase", StepStateType.PostCombatMain),
        ("combat on your turn", StepStateType.BeginningOfCombat),
        ("your end step", StepStateType.End),
    ];

    public string Id => "trigger.your-step";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.YourStep);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.2", "CR 503.1a", "CR 504.1", "CR 507.2", "CR 513.1");

    public TriggerDef.YourStep? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var words = phrase.Text[Prefix.Length..];
        foreach (var (printed, step) in Steps)
            if (words == printed) return new(step);
        return null;
    }

    public string Render(TriggerDef.YourStep node, IRenderer renderer)
    {
        foreach (var (words, step) in Steps)
            if (step == node.Step) return Prefix + words;
        throw new InvalidOperationException($"{Id} does not write {node}.");
    }
}
