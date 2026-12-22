using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.3a, 608.2b–c, 608.2h. Declare one target, create a cohort, then count a subtype for damage.</summary>
internal sealed class AttackSubtypeTokenDamagePartition : TriggeredLinePartition
{
    internal const string Name = "attack-subtype-tokens-then-damage";
    private const string Self = "this Vehicle";
    private const string Head = "Whenever " + Self + " attacks, ";
    private const string Then = ", then it deals X damage to any target, where X is the number of ";
    private static readonly TargetSpec Target = TargetSpec.AnyTarget();

    internal override string Id => Name;
    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.Sequence
        { Steps: [EffectDef.CreateCreatureTokens, EffectDef.DealDamage { Amount: QuantityDef.CountOf }] };
    internal override bool Accepts(TriggeredAbilityDef frame) => Shape(frame) is not null;

    internal static TriggeredAbilityDef? Read(Phrase phrase, string body, IGrammar grammar)
    {
        if (!body.StartsWith(Head, StringComparison.Ordinal)) return null;
        var split = body.IndexOf(Then, Head.Length, StringComparison.Ordinal);
        if (split < 0) return null;

        var session = Grammar.Engine.Start(phrase.Card);
        if (session.Read<TriggerDef>(NodeKind.Trigger, phrase with { Text = Head[..^2] }) is not TriggerDef.AttacksSelf attack
            || session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase with { Text = body[Head.Length..split] }) is not { } tokens
            || AffectedGroupFamily.ReadDeclarationGroup(body[(split + Then.Length)..]) is not { } group) return null;

        var damage = new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.CountOf(new Affected.Each(group)));
        var frame = new TriggeredAbilityDef(attack, new EffectDef.Sequence(Seq.Of<EffectDef>(tokens, damage)), Seq.Of(Target));
        if (RenderBody(frame, session) is not { } rendered || body != Head + rendered) return null;
        grammar.DeclareTarget(Target);
        return frame;
    }

    internal static string? RenderBody(TriggeredAbilityDef frame, IRenderer renderer)
    {
        if (Shape(frame) is not { } shape || AffectedGroupFamily.PrintDeclarationGroup(shape.Filter) is not { } group) return null;
        return renderer.Render(NodeKind.Effect, shape.Tokens) + Then + group;
    }

    private static (EffectDef.CreateCreatureTokens Tokens, ObjectFilter Filter)? Shape(TriggeredAbilityDef frame)
    {
        if (frame is not
            {
                When: TriggerDef.AttacksSelf { While: null, PrintedReference: Self },
                Effect: EffectDef.Sequence
                {
                    Steps:
                    [
                        EffectDef.CreateCreatureTokens
                        {
                            Count: QuantityDef.Fixed { Value: 3 }, Power: 1, Toughness: 1,
                            Colors: [ManaColor.Red], Subtypes: [var subtype], Keywords: [], Abilities.Count: 0, ExtraTypes.Count: 0,
                        } tokens,
                        EffectDef.DealDamage
                        {
                            Recipient: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
                            Amount: QuantityDef.CountOf { Group: var counted },
                            Players: DamagedPlayers.None, Dealer: null, PrintedSource: null, TrampleExcessToController: false,
                        },
                    ],
                },
                Targets: [var target], Optional: false, If: null, Word: null, FunctionsIn: ZoneType.Battlefield,
            } || target != Target || !CreatureTypes.IsCreatureType(subtype)) return null;

        var filter = ObjectFilter.Is(subtype) & ObjectFilter.YouControl;
        return counted == new Affected.Each(Selector.Permanents(filter)) ? (tokens, filter) : null;
    }
}
