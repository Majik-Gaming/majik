namespace Majik.Core.Simulation;

/// <summary>Documents why a field does not carry its value into a trusted game copy.</summary>
[AttributeUsage(AttributeTargets.Field)]
internal sealed class NotCopiedAttribute(CopyRule rule, string why) : Attribute
{
    public CopyRule Rule { get; } = rule;
    public string Why { get; } = why;
    public string? ReadBy { get; init; }
}

internal enum CopyRule { Transient, ItsOwn, Remade, LiveOnly }
