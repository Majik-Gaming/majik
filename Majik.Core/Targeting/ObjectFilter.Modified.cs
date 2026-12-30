namespace Majik.Core.Targeting;

public abstract partial record ObjectFilter
{
    internal static ObjectFilter Modified { get; } = new IsModified();
}
