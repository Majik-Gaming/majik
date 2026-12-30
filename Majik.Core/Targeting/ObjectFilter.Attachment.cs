using Majik.Core.Layers;

namespace Majik.Core.Targeting;

public abstract partial record ObjectFilter
{
    /// <summary>CR 301.5, 303.4. Read the current host of the candidate, keeping the source of the ability.</summary>
    internal sealed record AttachedToMatching(ObjectFilter Host) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            obj.AttachedTo is { } attachedTo && scope.View.Board.ProspectiveEntry != attachedTo
            && scope.View.Board.Find(attachedTo) is { IsPresentOnBattlefield: true } host
            && Host.Matches(scope, host, scope.View[attachedTo]);

        internal override CharacteristicSet Reads => Host.Reads;
    }

    /// <summary>CR 109.5, 303.4m. "Its controller" changes the player supplying facts; the ability still has its own source.</summary>
    internal sealed record ReadAsController(ObjectFilter Condition) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            Condition.Matches(scope with { You = now.Controller }, obj, now);

        internal override CharacteristicSet Reads => Condition.Reads | CharacteristicSet.Controller;
    }
}
