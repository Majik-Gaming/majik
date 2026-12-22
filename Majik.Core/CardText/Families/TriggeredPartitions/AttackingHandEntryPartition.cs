using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever this creature attacks, you may put a (creature type) creature card from your hand onto the battlefield
/// tapped and attacking", with pack tactics' "if" or with none (CR 508.3a, 508.4, 603.4).</summary>
internal sealed partial class AttackingHandEntryPartition : TriggeredLinePartition
{
    internal const string Name = "attacking-hand-entry";
    private const string PackTactics = "Pack tactics";

    [GeneratedRegex(@"^you may put (?<article>an?) (?<type>[A-Z][A-Za-z-]*) creature card from your hand onto the battlefield tapped and attacking$")]
    private static partial Regex Instruction();

    internal override string Id => Name;

    internal override bool RequiresCreature => true;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.MayPutFromHand { EntersTappedAndAttacking: true }
        || frame.If is ConditionDef.AttackedWithTotalPower;

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.AttacksSelf { PrintedReference: "this creature", While: null },
        Effect: EffectDef.MayPutFromHand
        {
            What: CostSpellFilter.Both, MaximumManaValue: null, StampsEntry: false, EntersTappedAndAttacking: true,
        } put,
        Targets.Count: 0, Optional: false, FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    } && put.What.CreatureSubtype is { } type && CreatureTypes.IsCreatureType(type)
        && (frame.If is null && frame.Word is null
            || frame.If is ConditionDef.AttackedWithTotalPower && frame.Word == PackTactics);

    /// <summary>The line's frame for the words after its head and its "if", or null when they are not this shape.</summary>
    internal static TriggeredAbilityDef? Read(TriggerDef trigger, string effect, string? word, ConditionDef? condition)
    {
        if (Instruction().Match(effect) is not { Success: true } m) return null;
        var name = m.Groups["type"].Value;
        if (!Enum.TryParse<CardSubtype>(name, out var type) || type.ToString() != name
            || SliceInfo.Article(name) != m.Groups["article"].Value) return null;
        var frame = new TriggeredAbilityDef(trigger,
            new EffectDef.MayPutFromHand(CostSpellFilter.CreatureOfSubtype(type)) { EntersTappedAndAttacking = true })
        {
            Word = word,
            If = condition,
        };
        return Matches(frame) ? frame : null;
    }

    internal static string? Render(TriggeredAbilityDef frame) =>
        Matches(frame) && ((EffectDef.MayPutFromHand)frame.Effect).What.CreatureSubtype is { } type
            ? $"you may put {SliceInfo.Article(type.ToString())} {type} creature card from your hand onto the battlefield "
                + "tapped and attacking"
            : null;
}
