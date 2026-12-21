using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Simulation;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PrintedOffspringDefCase : FrameCase<PrintedOffspringDef>
{
    private const string Keyword = OffspringAbility.Keyword;
    private const string Cost = "{1}{U}";

    private static readonly CopyReading Marker = new("its Offspring keyword",
        (copy, _) => copy.HasEffectiveKeyword(Keyword) ? [Keyword] : [], eachOnce: true);

    private static readonly CopyReading Trigger = new("its linked Offspring trigger",
        (copy, _) => copy.Abilities.OfType<TriggeredAbility>()
            .Where(ability => ReferenceEquals(ability.Source, copy) && ability.Program is TriggerProgram.OffspringProgram)
            .Select(ability => ((TriggerProgram.OffspringProgram)ability.Program!).Payment.Cost.ToBraceString()),
        eachOnce: true);

    protected override PrintedOffspringDef Make() => new(new CostDef.Mana(Cost));

    protected override Shown<BuiltAbility> Built(PrintedOffspringDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter), (Keyword, frame.Price.Cost)),
            BuiltAbility.Of<TriggeredAbility>(trigger =>
                ((TriggerProgram.OffspringProgram?)trigger.Program)?.Payment.Cost.ToBraceString(), frame.Price.Cost));

    protected override Shown<CopySighting> OnACopy(PrintedOffspringDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Marker, Keyword), new CopySighting(Trigger, frame.Price.Cost));
}
