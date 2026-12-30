using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The sacrifice is optional and its resulting destroy trigger has a separate target (CR 603.12, 701.21a).</summary>
public sealed class SacrificeReflexiveEffectFamily : INodeFamily<EffectDef.WhenYouDo>
{
    private const string Start = "you may sacrifice a creature. When you do, ";

    public string Id => "effect.sacrifice-reflexive";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.WhenYouDo);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 603.12", "CR 701.21a"],
        Form = ProofForm.PerCardGames,
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349015832",
    };

    public EffectDef.WhenYouDo? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Start, StringComparison.Ordinal)) return null;
        var trigger = Grammar.Engine.Start(phrase.Card);
        if (trigger.Read<EffectDef.Destroy>(NodeKind.Effect, phrase with { Text = phrase.Text[Start.Length..] })
                is not { Who: Affected.Target { Slot: 0 }, CantBeRegenerated: false, OnlyWithManaValue: null } destroy
            || trigger.Targets is not [var target] || TargetPhraseFamily.Print(target) != "target creature or planeswalker")
            return null;
        return new(new EffectDef.SacrificeOne(CardType.Creature, Optional: true), new(),
            new TriggeredAbilityDef(new TriggerDef.Reflexive(), destroy, Seq.Of(target)));
    }

    public string Render(EffectDef.WhenYouDo node, IRenderer renderer)
    {
        var trigger = Grammar.Engine.Start();
        trigger.UseTargets([.. node.Then.Targets]);
        return Start + trigger.Render(NodeKind.Effect, node.Then.Effect);
    }
}
