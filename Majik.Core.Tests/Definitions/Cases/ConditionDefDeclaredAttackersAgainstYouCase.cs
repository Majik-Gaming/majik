using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefDeclaredAttackersAgainstYouCase : RecordCase<ConditionDef.DeclaredAttackersAgainstYou>
{
    protected override ConditionDef.DeclaredAttackersAgainstYou Make() => new(2);
}
