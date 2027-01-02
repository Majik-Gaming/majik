using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The spell itself supplies the cast to the instruction (CR 601.2i, 608.2h).</summary>
internal sealed class SelfCastRow : WatchedTriggerEventRow<TriggerDef.SelfCast>
{
    internal override string Id => "self-cast";
    internal override ZoneType FunctionsIn => ZoneType.Stack;
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.CastManaSpent;
    internal override bool AcceptsInstruction(EffectDef effect) =>
        effect is EffectDef.CopySpell { Subject: SpellCopySubject.TriggeringCast, Policy: SpellCopyTargetPolicy.Keep }
            or EffectDef.CreateCreatureTokens { Abilities: [QuotedAbilityDef] }
            or EffectDef.CreateCreatureTokens { Count: QuantityDef.TriggeringCastManaSpent { SaysCastIt: true } }
            or EffectDef.ReturnFromGraveyard { Who: Affected.YourGraveyardCards { Filter: Targeting.ObjectFilter.HasName } }
            or EffectDef.MayPay { Price: CostDef.Mana, Then: EffectDef.Instructions { Steps: [EffectDef.GainControl, ..] } };

    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.SelfCast()];

    protected override string SourceIn(TriggerDef.SelfCast trigger, DefinitionSourceWriter writer) => "new TriggerDef.SelfCast()";
}

/// <summary>The fixed head refers to the spell that has the ability (CR 201.5, 603.2).</summary>
public sealed class SelfCastTriggerFamily : INodeFamily<TriggerDef.SelfCast>
{
    internal const string Head = "When you cast this spell";

    public string Id => "trigger.self-cast";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.SelfCast);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 113.6k", "CR 601.2i", "CR 603.2");

    public TriggerDef.SelfCast? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Head ? new() : null;
    public string Render(TriggerDef.SelfCast node, IRenderer renderer) => Head;
}
