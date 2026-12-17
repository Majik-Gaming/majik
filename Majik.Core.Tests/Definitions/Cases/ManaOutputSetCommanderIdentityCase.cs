using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ManaOutputSetCommanderIdentityCase : RecordCase<ManaOutputSet.CommanderIdentity>
{
    protected override ManaOutputSet.CommanderIdentity Make() => new();
}
