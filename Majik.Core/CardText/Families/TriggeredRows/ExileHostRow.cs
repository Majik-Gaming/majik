using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Exile the named host without a target (CR 115.10a, 303.4m, 608.2h, 701.13a).</summary>
internal sealed class ExileHostRow : TriggerInstructionRow
{
    internal const string Partition = "exile-host";
    internal override string Id => Partition;
    internal override bool HasTriggerRoute => false;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.Exile), InstructionHost.Activation,
        ["exile enchanted ", "exile equipped "]);
    internal override bool Records(EffectDef effect) => effect is EffectDef.Exile { Who: Affected.AttachedHost };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.Exile
        { Who: Affected.AttachedHost, UntilSourceLeaves: null, ForLinked: false, MayExileSecondInOwnMain: false };
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Host;
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["exile enchanted ", "exile equipped "];
    internal override bool Joins(EffectDef effect) => true;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        session.Read<EffectDef.Exile>(NodeKind.Effect, phrase);
}
