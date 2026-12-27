namespace Majik.Core.Game;

/// <summary>Declares that this type creates a cast while an effect resolves (CR 608.2g). <c>CastPermissionGuardTests</c>
/// compares the declarations with the uses of <see cref="EffectCast"/>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class CastsWhileResolvingAttribute : Attribute;
