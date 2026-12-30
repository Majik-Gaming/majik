using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>A special action to play a land by this permanent's controller (CR 305.1, 305.4).</summary>
    public sealed record AnotherLandPlayed : TriggerDef
    {
        internal override string Words => "you play another land";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<LandPlayedEvent>((played, ability) =>
                !ReferenceEquals(source, played.Land) && played.Player == Triggers.You(ability, builtFor));
    }
}

internal sealed class LandPlayedEvent(Player player, ICard land) : GameEvent
{
    internal Player Player => player;
    internal ICard Land => land;
}
