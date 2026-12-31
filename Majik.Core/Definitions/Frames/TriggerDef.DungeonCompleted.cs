using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing as the controller completes a dungeon (CR 309.7, 603.2).</summary>
    public sealed record DungeonCompleted : TriggerDef
    {
        internal override string Words => "you complete a dungeon";
        internal override Referent Referent => Referent.None;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new DungeonCompletedCondition();
    }
}
