using Majik.Core.Effects;
using Xunit;

namespace Majik.TestSupport;

/// <summary>
/// #5873. Observe damage checks without changing the prevention decision. These small
/// scenarios need only a handful, including order previews. Bound them independently
/// of the production depth check so even reverting the whole fix fails a test safely.
/// </summary>
public sealed class DamageRecursionGuard : IDamagePreventionSuppressor
{
    private int _checks;

    public bool Suppresses(DamageIntent intent)
    {
        Assert.True(++_checks <= 32, "Unexpected repeated damage while applying a prevention rider.");
        return false;
    }
}
