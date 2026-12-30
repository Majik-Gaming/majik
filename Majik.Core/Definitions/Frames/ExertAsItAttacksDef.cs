using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

/// <summary>"You may exert this creature as it attacks. When you do, ..." (CR 701.43d, 508.1g): an optional cost to
/// attack, and the ability linked to it, which triggers only when the cost was paid and chooses its targets then
/// (CR 603.12, 607.2h).</summary>
public sealed record ExertAsItAttacksDef : FrameDef
{
    internal const string Open = "You may exert this creature as it attacks. When you do, ";

    internal const string OncePerTurn =
        "If this creature hasn't been exerted this turn, you may exert it as it attacks. When you do, ";

    public ExertAsItAttacksDef(TriggeredAbilityDef whenYouDo, bool onlyIfNotExerted = false)
    {
        ArgumentNullException.ThrowIfNull(whenYouDo);
        if (whenYouDo.When is not TriggerDef.Reflexive { Instruction: not null })
            throw new ArgumentException("The linked ability is reflexive and keeps its words (CR 603.12).",
                nameof(whenYouDo));
        WhenYouDo = whenYouDo;
        OnlyIfNotExerted = onlyIfNotExerted;
    }

    public TriggeredAbilityDef WhenYouDo { get; }

    /// <summary>"If this creature hasn't been exerted this turn".</summary>
    public bool OnlyIfNotExerted { get; }

    private string Instruction => ((TriggerDef.Reflexive)WhenYouDo.When).Instruction!;

    internal string PrintedText => (OnlyIfNotExerted ? OncePerTurn : Open) + Instruction + ".";

    internal override string? SourceIn(DefinitionSourceWriter writer) => null;

    internal override void Materialize(FrameBuildContext context) => context.Add(new ExertAsItAttacksAbility(
        (Permanent)context.Card, context.Owner, "When you do, " + Instruction + ".", WhenYouDo, OnlyIfNotExerted));
}
