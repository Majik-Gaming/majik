using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Simulation;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PrintedSquadDefCase : FrameCase<PrintedSquadDef>
{
    private const string Keyword = PrintedSquadDef.NameOfKeyword;

    private static readonly CopyReading Marker = new("its Squad keyword",
        (copy, _) => copy.HasEffectiveKeyword(Keyword) ? [Keyword] : [], eachOnce: true);

    private static readonly CopyReading Trigger = new("its linked Squad trigger",
        (copy, _) => copy.Abilities.OfType<TriggeredAbility>()
            .Where(ability => ReferenceEquals(ability.Source, copy))
            .Select(ability => ability.Program).OfType<TriggerProgram.SquadProgram>()
            .Select(program => program.Instance.Price.ToBraceString()), eachOnce: true);

    protected override PrintedSquadDef Make() => new(new CostDef.Mana("{1}{U}"));

    protected override Shown<BuiltAbility> Built(PrintedSquadDef frame) =>
        Shown<BuiltAbility>.Of(
            BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter), (Keyword, frame.Price.Cost)),
            BuiltAbility.Of<TriggeredAbility>(trigger =>
                (trigger.Program as TriggerProgram.SquadProgram)?.Instance.Price.ToBraceString(), frame.Price.Cost));

    protected override Shown<CopySighting> OnACopy(PrintedSquadDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Marker, Keyword), new CopySighting(Trigger, frame.Price.Cost));
}
