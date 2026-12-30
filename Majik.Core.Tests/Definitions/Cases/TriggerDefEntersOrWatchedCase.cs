using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefEntersOrWatchedCase : RecordCase<TriggerDef.EntersOrWatched>
{
    protected override TriggerDef.EntersOrWatched Make() => new(Cast(5), "this creature");

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.EntersOrWatched(Cast(6), "this creature"),
        new TriggerDef.EntersOrWatched(Cast(5), "this enchantment"),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        // The joined event is a cast of yours.
        Refuse(() => new TriggerDef.EntersOrWatched(new TriggerDef.SpellCast(TriggerPlayer.APlayer, null), "this creature")),
    ];

    private static TriggerDef.SpellCast Cast(int manaValue) =>
        new(TriggerPlayer.You, null) { ManaValue = new TriggerDef.SpellCast.ManaValueTest.AtLeast(manaValue) };
}
