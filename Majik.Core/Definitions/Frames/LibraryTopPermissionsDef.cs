using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>CR 401.4, 401.5. A permanent's controller may privately look at their library's top card.</summary>
public sealed record LibraryTopLookDef : FrameDef
{
    internal sealed class Permission : FrameBuildContext.StaticAbility;

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, new Permission(),
            new ZonePlayPermission { From = ZoneType.Library, TopVisibility = LibraryTopVisibility.Controller });
}

/// <summary>CR 601.3e, 601.2i. A creature cast under this power-qualified library permission gains haste.</summary>
public sealed record LibraryTopCreatureHasteDef : FrameDef
{
    public LibraryTopCreatureHasteDef(int minimumPower)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minimumPower);
        MinimumPower = minimumPower;
    }

    public int MinimumPower { get; }

    internal sealed class Permission(int minimumPower) : FrameBuildContext.StaticAbility
    {
        internal int MinimumPower { get; } = minimumPower;
    }

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, new Permission(MinimumPower), new ZonePlayPermission
        {
            From = ZoneType.Library,
            CreaturePower = new CostSpellFilter.CreaturePower(new ObjectFilter.PowerCompared(MinimumPower, AtLeast: true)),
            GrantsCastHaste = true,
        });
}
