using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Simulation;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PrintedManaWardDefCase : FrameCase<PrintedManaWardDef>
{
    private static readonly CopyReading InstalledWard = new("its printed ward trigger",
        (copy, _) =>
        {
            var abilities = copy.Abilities;
            // CR 707.2, 611.3a: a live grant on the copy is independent of the ward it copied.
            var grants = copy.ActiveEffects?.GrantedAbilityObjects(copy, includeCopied: false);
            return abilities.OfType<TriggeredAbility>()
                .Where(trigger => ReferenceEquals(trigger.Source, copy) && grants?.Contains(trigger) != true)
                .Select(Price).OfType<string>();
        },
        eachOnce: true);

    protected override PrintedManaWardDef Make() => new(new CostDef.Mana("{1}{U/P}"));

    protected override Shown<BuiltAbility> Built(PrintedManaWardDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter),
                (PrintedManaWardDef.WardKeyword, frame.Price.Cost)),
            BuiltAbility.Of<TriggeredAbility>(Price, frame.Price.Cost));

    protected override Shown<CopySighting> OnACopy(PrintedManaWardDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(InstalledWard, frame.Price.Cost));

    private static string? Price(TriggeredAbility trigger) =>
        (trigger.Program as TriggerProgram.WardProgram)?.Mana?.ToBraceString();
}
