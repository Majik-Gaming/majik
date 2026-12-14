using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Tests.Helpers;

/// <summary>What the "enter as a copy" termination tests (#5825) watch in a game.</summary>
internal static class CopyEntryGame
{
    /// <summary>
    /// Ends a loop by count rather than by the clock: the bus looks at every replacement
    /// once a step, so a card whose entry is looked at far more often than it has abilities
    /// is being replaced again and again. It never applies.
    /// </summary>
    public static void BoundEntrySteps(TestGame game, int most = 200) =>
        BoundEntrySteps(game.Services.Replacements, most);

    /// <summary><see cref="BoundEntrySteps(TestGame, int)"/> on a bus of its own game.</summary>
    public static void BoundEntrySteps(ReplacementBus bus, int most = 200)
    {
        var looked = new Dictionary<ICard, int>(ReferenceEqualityComparer.Instance);
        bus.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) =>
            {
                if (move.ToZone != ZoneType.Battlefield) return false;
                looked[move.Card] = looked.GetValueOrDefault(move.Card) + 1;
                if (looked[move.Card] > most)
                    throw new InvalidOperationException($"{move.Card.Name}'s entry is replaced again and again");
                return false;
            },
            (move, _) => move,
            step: ReplacementStep.EnterAsCopy));
    }

    /// <summary>
    /// What <paramref name="seat"/> is offered each time it is asked what to enter as a copy
    /// of. It answers the first one offered unless <paramref name="answer"/> says otherwise;
    /// the argument is the ask's number, from 0.
    /// </summary>
    public static List<IReadOnlyList<ICard>> Asks(
        TestGame game, Player seat, Func<IReadOnlyList<ICard>, int, ICard?>? answer = null) =>
        Asks(game.Script(seat), answer);

    /// <summary><see cref="Asks(TestGame, Player, Func{IReadOnlyList{ICard}, int, ICard?}?)"/> for one seat's script.</summary>
    public static List<IReadOnlyList<ICard>> Asks(
        ScriptedAgent script, Func<IReadOnlyList<ICard>, int, ICard?>? answer = null)
    {
        var asks = new List<IReadOnlyList<ICard>>();
        void Queue() => script.QueueFromPile(offered =>
        {
            asks.Add(offered);
            if (asks.Count > 8) throw new InvalidOperationException("the copy choice is offered again and again");
            Queue();
            return answer is null ? offered[0] : answer(offered, asks.Count - 1);
        });
        Queue();
        return asks;
    }

    /// <summary>The copy effects registered on <paramref name="permanent"/>.</summary>
    public static int CopyEffectsOn(TestGame game, ICard permanent) =>
        game.Services.Effects.RegisteredEffects.Count(effect =>
            effect is DefinedEffect { Layer: Layer.Copy } copy && ReferenceEquals(copy.Anchor, permanent));
}
