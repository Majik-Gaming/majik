using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"untap up to five lands" (CR 115.10a, 608.2d): chosen as it resolves, from every player's lands.</summary>
internal sealed class UntapChosenInstructionGame : TriggerInstructionGame
{
    private readonly Dictionary<TestGame, Permanent[]> _lands = [];

    internal override string Id => "untap-chosen";

    internal override IReadOnlyList<string> Words => ["untap up to two lands", "untap up to five lands", "untap up to seven lands"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        _lands[game] = TappedLands.Put(game, you, TappedLands.Count(words));

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var lands = _lands[game];
        var most = TappedLands.Count(words);
        // An untap step may have passed since they were put out.
        foreach (var land in lands.Where(land => !land.IsTapped)) land.Tap();
        return times => TappedLands.Check(lands, Math.Min(times * most, lands.Length));
    }
}
