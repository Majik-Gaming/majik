using Majik.Core.Definitions;
using Majik.Core.Tokens;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CreateRoleCase : RecordCase<EffectDef.CreateRole>
{
    protected override EffectDef.CreateRole Make() => new(PredefinedToken.RoyalRole, new Affected.Target(0));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.CreateRole(PredefinedToken.CursedRole, new Affected.Target(0)),
        new EffectDef.CreateRole(PredefinedToken.RoyalRole, new Affected.ThisObject("it")),
    ];
}
