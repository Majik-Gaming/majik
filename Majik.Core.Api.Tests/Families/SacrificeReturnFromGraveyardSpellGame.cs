using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SacrificeReturnFromGraveyardSpellGame : BoardSpellGame
{
    internal const string Partition = "sacrifice-return-from-graveyard";
    internal override string Row => Partition;
    internal override string Words =>
        "you may sacrifice a Klingon or Warrior. If you do, return all other Klingon and Warrior creature cards from your graveyard to the battlefield";

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("If you do", "When you do", StringComparison.Ordinal),
        Words.Replace("creature cards", "permanent cards", StringComparison.Ordinal),
        Words.Replace("your graveyard", "all graveyards", StringComparison.Ordinal),
        Words + " tapped",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var pairs = casters.Select(caster =>
        {
            var fodder = Warrior(game, caster, ZoneType.Battlefield);
            var sameName = Warrior(game, caster, ZoneType.Graveyard);
            game.Script(caster).QueueYesNo(true);
            return (Fodder: fodder, SameName: sameName, Caster: caster);
        }).ToArray();
        var opposing = casters.Contains(foe) ? null : Warrior(game, foe, ZoneType.Graveyard);
        return new(() => pairs.All(pair => pair.Fodder.Zone == ZoneType.Graveyard
                && pair.SameName.Zone == ZoneType.Battlefield && pair.SameName.Controller == pair.Caster)
            && opposing is null or { Zone: ZoneType.Graveyard } ? "paid and returned" : "different objects moved",
            "paid and returned");
    }

    internal static Permanent Warrior(TestGame game, Player player, ZoneType zone, int size = 2) =>
        (Permanent)game.Place(player, DefinitionBuild.Build(CardDefinition.Creature("Fixture Warrior", "{1}{B}", size, size)
            .WithSubtype(CardSubtype.Warrior).Build(), player), zone);
}
