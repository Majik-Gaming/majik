using Majik.Core.Cards.Types;

namespace Majik.Core.Definitions;

/// <summary>Additional types, subtypes and base size of a card outside the battlefield (CR 113.6c, 604.3).</summary>
public sealed record OffBattlefieldCharacteristicsDef(
    Seq<CardType> Types, Seq<CardSubtype> Subtypes, int Power, int Toughness) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.SetOffBattlefieldCharacteristics(this);
}
