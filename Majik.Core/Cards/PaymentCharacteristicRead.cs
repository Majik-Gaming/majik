using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>Inputs of a legacy characteristic callback (CR 613.4). Payment can
/// prove a callback's result stays fixed without evaluating it on a simulated board.</summary>
internal sealed record PaymentCharacteristicRead(CharacteristicSet Fields = CharacteristicSet.None,
    PaymentReadInputs Inputs = PaymentReadInputs.None, ViewSelector? Objects = null)
{
    internal CharacteristicSet Reads => Fields | CharacteristicSet.Controller | (Objects?.Reads ?? CharacteristicSet.None);

    internal static PaymentCharacteristicRead Life { get; } = new(Inputs: PaymentReadInputs.Life);
    internal static PaymentCharacteristicRead Graveyard { get; } = new(CharacteristicSet.Types,
        Objects: (ViewSelector)Selector.CardsIn(ZoneType.Graveyard, !ObjectFilter.Token));
    internal static PaymentCharacteristicRead Artifacts { get; } = Battlefield(ObjectFilter.Is(CardType.Artifact));
    internal static PaymentCharacteristicRead OtherArtifacts { get; } = Battlefield(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.Other);
    internal static PaymentCharacteristicRead Domain { get; } = Battlefield(ObjectFilter.Is(CardType.Land),
        CharacteristicSet.Subtypes | CharacteristicSet.Abilities);

    internal static PaymentCharacteristicRead Battlefield(ObjectFilter filter, CharacteristicSet fields = CharacteristicSet.None) =>
        new(fields, Objects: (ViewSelector)Selector.Permanents(filter & ObjectFilter.YouControl));

    internal static PaymentCharacteristicRead Subtype(CardSubtype subtype) => Battlefield(ObjectFilter.Is(subtype),
        CharacteristicSet.Types | CharacteristicSet.Abilities);
}
