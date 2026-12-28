namespace Majik.Core.Definitions.Metadata;

/// <summary>Chooses a validated constructor, static factory or static singleton property.</summary>
[AttributeUsage(AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property)]
internal sealed class DefinitionConstructorAttribute : Attribute;

/// <summary>Maps a field or parameter to its semantic property, or includes a projected property, under another
/// member name if one is given (that of the derived property it stands for).</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Property)]
internal sealed class DefinitionMemberAttribute(string? name = null) : Attribute
{
    public string? Name { get; } = name;
}

/// <summary>Documents state that construction recovers from the semantic members, optionally for one variant.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
internal sealed class DefinitionDerivedAttribute(string reason, Type? forVariant = null) : Attribute
{
    public string Reason { get; } = reason;
    public Type? ForVariant { get; } = forVariant;
}

/// <summary>Identifies a runtime-only variant of a type shared with definition data.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
internal sealed class DefinitionRuntimeOnlyAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}

/// <summary>Use a shape's single scalar member directly when the slot identifies the shape.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
internal sealed class DefinitionScalarAttribute : Attribute;

/// <summary>Uses the envelope's card name when this name is omitted.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class DefinitionCardNameAttribute : Attribute;
