using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AttackTaxDefCase : FrameCase<AttackTaxDef>
{
    private static readonly CopyReading Taxes = new("its live attack taxes", (copy, _) =>
        copy.Controller!.Game!.Services.AttackRestrictions.Active.OfType<PayPerAttackerRestriction>()
            .Where(tax => ReferenceEquals(tax.Source, copy)).Select(tax => (object?)tax.Terms));

    protected override AttackTaxDef Make() => new(null, true, Quantity.Of(2));

    // CR 604.1, 613.1f: a removable static ability, whose tax is a registration held while the permanent is there.
    protected override Shown<BuiltAbility> Built(AttackTaxDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(AttackTaxDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Taxes, (frame.Attackers, frame.Planeswalkers, frame.Generic)));
}
