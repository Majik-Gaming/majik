using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The condition side of a product row's games: it makes the condition true and false for "you". A new condition
/// row brings one of these and no event and no instruction.</summary>
internal abstract class TriggerConditionGame : ITriggeredPartition
{
    internal static IReadOnlyList<TriggerConditionGame> All { get; } = TriggeredLinePartition.Discover<TriggerConditionGame>();

    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>The words after "if", each a condition the row holds.</summary>
    internal abstract IReadOnlyList<string> Texts { get; }

    /// <summary>A fact of the turn, once true, stays true, so no game turns it false while the ability waits.</summary>
    internal virtual bool CanBecomeFalse => true;

    /// <summary>Whether the same source can make a false condition true by resolution.</summary>
    internal virtual bool CanBecomeTrue => true;

    /// <summary>This condition is played in a dedicated game in place of the end-step fixture.</summary>
    internal virtual bool HasDedicatedGame => false;

    /// <summary>The seats the game needs, when it needs more than a library.</summary>
    internal virtual TestSeat Seat() => new(Deck: ScenarioKit.Library);

    internal virtual GameFormat Format => GameFormat.Modern;

    /// <summary>Makes the condition of <paramref name="text"/> hold, or not, for <paramref name="you"/>. It is called again
    /// with the other value while the game runs, at any priority.</summary>
    internal abstract void Set(TestGame game, Player you, string text, bool met);

    /// <summary>A permanent of <paramref name="owner"/> that enters now.</summary>
    protected static Permanent Enter(TestGame game, Player owner, CardDefinition definition) =>
        (Permanent)game.Enter(owner, (Card)DefinitionBuild.Build(definition, owner));

    protected static Permanent Put(TestGame game, Player owner, CardDefinition definition) =>
        (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition, owner));

    protected static CardDefinition Artifact(string name = "Fixture Relic") =>
        CardDefinition.Artifact(name, "").Build();

    protected static CardDefinition Creature(int power, string name = "Fixture Grunt") =>
        CardDefinition.Creature(name, "", power, 4).Build();

    /// <summary>Removes what <paramref name="of"/> of <paramref name="you"/> matches, but never the source.</summary>
    protected static void Remove(TestGame game, Player you, Func<Permanent, bool> of)
    {
        foreach (var card in you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(of).ToArray())
            game.Leave(card, ZoneType.Graveyard);
    }
}
