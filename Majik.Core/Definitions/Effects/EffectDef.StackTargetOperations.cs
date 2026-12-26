namespace Majik.Core.Definitions;

[Flags]
internal enum StackTargetOperations
{
    None = 0,
    Copy = 1,
    Return = 2,
    CopyAndReturn = Copy | Return,
}

public abstract partial record EffectDef
{
    /// <summary>What this instruction does to the spell named by a target slot.</summary>
    internal virtual StackTargetOperations StackOperationsAt(int slot) => StackTargetOperations.None;
}
