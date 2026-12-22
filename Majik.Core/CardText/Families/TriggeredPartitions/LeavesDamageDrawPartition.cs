using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.6c, 603.10a, 608.2h, 121.2c. The permanent leaves and each player draws by the damage that sources they
/// controlled dealt to it this turn.</summary>
internal sealed partial class LeavesDamageDrawPartition : TriggeredLinePartition
{
    internal const string Name = "leaves-damage-draw";

    [GeneratedRegex(@"^When (?<self>.+) leaves the battlefield, each player draws cards equal to the amount of damage dealt to "
        + @"\k<self> this turn by sources they controlled\.$")]
    private static partial Regex Printed();

    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.PlayersDraw
        { Count: QuantityDef.DamageDealtToSourceByThatPlayer };
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    private static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.LeavesSelf { PrintedReference: not null },
        Effect: EffectDef.PlayersDraw
        {
            Who: Drawers.Each { Group: DamagedPlayers.Each }, Count: QuantityDef.DamageDealtToSourceByThatPlayer,
        },
        Targets.Count: 0, Word: null, If: null, Optional: false, RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield,
    };

    internal static TriggeredAbilityDef? Read(string text, CardEntity? card) =>
        Printed().Match(text) is { Success: true } match && SelfReference.IsWholeReference(match.Groups["self"].Value, card)
            ? new(new TriggerDef.LeavesSelf(match.Groups["self"].Value),
                new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), new QuantityDef.DamageDealtToSourceByThatPlayer()))
            : null;

    internal static string? Render(TriggeredAbilityDef frame) =>
        Matches(frame) && frame.When is TriggerDef.LeavesSelf { PrintedReference: { } self }
            ? $"When {self} leaves the battlefield, each player draws cards equal to the amount of damage dealt to {self} "
                + "this turn by sources they controlled."
            : null;
}
