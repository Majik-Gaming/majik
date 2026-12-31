using Majik.Core.Layers;

namespace Majik.Core.Targeting;

public abstract partial record ObjectFilter
{
    public static ObjectFilter YouHaveCompletedDungeon { get; } = new YouCompletedDungeon();
    public static ObjectFilter YouHaveTheInitiative { get; } = new YouHoldInitiative();

    internal sealed record YouCompletedDungeon : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.You) is { CompletedDungeon: true };
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record YouHoldInitiative : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.You) is { HoldsInitiative: true };
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }
}
