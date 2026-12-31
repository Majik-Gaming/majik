namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    public enum AttackedSide
    {
        Any,
        You,
        YouOrYourPlaneswalker,
        Opponent,
        OpponentOrTheirPlaneswalker,
        EnchantedPlayer,
    }
}
