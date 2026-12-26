namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>How many cards the player chosen as the target would hold after this, of <paramref name="cards"/> before it:
    /// what the instruction makes them draw and discard, a short hand emptied and no more (CR 121.2, 609.3, 701.9a). For bot
    /// target and cast choices, which read hand sizes alone. Replacements are not applied.</summary>
    public virtual int HandOfTargetAfter(int cards) => cards;
}
