using Majik.Core.Definitions;

namespace Majik.TestSupport;

/// <summary>The target declarations carried by effects which set up their own reflexive firing (CR 603.12).</summary>
public static class DefinitionReflexiveFrames
{
    public static IEnumerable<TriggeredAbilityDef> In(EffectDef? effect)
    {
        switch (effect)
        {
            case EffectDef.WhenYouDo reflexive:
                yield return reflexive.Then;
                foreach (var frame in In(reflexive.Action)) yield return frame;
                foreach (var frame in In(reflexive.Continuation)) yield return frame;
                foreach (var frame in In(reflexive.Then.Effect)) yield return frame;
                break;
            case EffectDef.Sequence sequence:
                foreach (var step in sequence.Steps)
                    foreach (var frame in In(step))
                        yield return frame;
                break;
            case EffectDef.Modal modal:
                foreach (var mode in modal.Modes)
                    foreach (var frame in In(mode.Effect))
                        yield return frame;
                break;
        }
    }
}
