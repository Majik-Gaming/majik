using Majik.Core.Game;

namespace Majik.Core.Tests.Simulation;

internal sealed class CleanupLifetimeValue : FieldValue<CleanupLifetime>
{
    protected override CleanupLifetime Make(FieldPosition p) => new(p.Second ? 2 : 1);
}
