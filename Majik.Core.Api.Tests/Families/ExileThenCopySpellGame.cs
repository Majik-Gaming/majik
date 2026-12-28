using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ExileThenCopySpellGame : BoardSpellGame
{
    internal const string Partition = "exile-then-copy";
    internal override string Row => Partition;
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => "exile target nonland permanent. Each player other than its controller creates a token that's a copy of it";

    internal override IEnumerable<string> OtherWords =>
    [
        "exile target nonland permanent. Each player creates a token that's a copy of it",
        "exile target nonland permanent. Draw a card",
        "exile target nonland permanent. Each player other than its controller creates a token that's a copy of this spell",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var original = Put(game, foe, "Serra Angel");
        var other = Put(game, casters[0], "Darksteel Relic");
        Put(game, foe, "Forest");
        var expected = game.Players.Select(player => player == foe ? 0 :
            1 << player.Zones.Battlefield.CardsView.Count(card => card.Name is "Doubling Season" or "Parallel Lives"));
        return new(() => $"{original.Zone}|{string.Join(',', game.Players.Select(Angels))}",
            $"{ZoneType.Exile}|{string.Join(',', expected)}")
        {
            Chosen = [original],
            Named = [original, other],
        };
    }

    private static int Angels(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>().Count(
        permanent => permanent is { Name: "Serra Angel", IsToken: true } && permanent.Controller == player
            && permanent.Owner == player && permanent.GetEffectivePower() == 4 && permanent.HasEffectiveKeyword("Flying"));
}
