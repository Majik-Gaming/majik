using Majik.Core.Cards;

namespace Majik.Core.Abilities;

/// <summary>
/// "Put onto the battlefield with this ability", as a fact of one entry. An ability is told apart by the object that has
/// it (CR 400.7: a permanent that left and returned is another one) and by the copy effect that gave it (CR 707.2). A
/// copy of the firing on the stack has both (CR 707.10), and a change of controller changes neither (CR 603.3a).
/// </summary>
internal sealed record PutWithAbility(ObjectRef Source, Layers.Timestamp CopyEffect);
