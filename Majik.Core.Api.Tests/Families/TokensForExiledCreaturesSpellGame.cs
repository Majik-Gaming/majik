using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TokensForExiledCreaturesSpellGame : BoardSpellGame
{
    internal const string Partition = "tokens-for-exiled-creatures";
    internal const string Printed = "Exile X target creatures. For each creature exiled this way, its controller creates a 2/2 green Boar creature token.";
    internal override string Row => Partition;
    internal override string Words => SliceInfo.Lower(Printed[..^1]);

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("its controller", "its owner", StringComparison.Ordinal),
        Words.Replace("X target creatures", "any number of target creatures", StringComparison.Ordinal),
        Words.Replace("creature exiled this way", "target creature", StringComparison.Ordinal),
        Words.Replace("a 2/2 green Boar creature token", "a Treasure token", StringComparison.Ordinal),
        Words + ". Draw a card",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var caster = casters[0];
        var targets = new[] { Put(game, foe, "Grizzly Bears"), Put(game, caster, "Ornithopter"), Put(game, foe, "Darksteel Myr") };
        var tokenWords = words.Split(" creates ", StringSplitOptions.None)[1].Split(' ');
        var name = tokenWords[3] + " Token";
        var body = tokenWords[1];
        var color = tokenWords[2];
        var flies = words.EndsWith(" with flying", StringComparison.Ordinal);
        var controllers = new[] { caster.Name, foe.Name, foe.Name }.Order(StringComparer.Ordinal);
        return new(() => string.Join(' ', targets.Select(card => card.Zone)) + "|" + string.Join(' ',
                game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()
                    .Where(permanent => permanent.IsToken)
                    .Select(token => $"{token.Name}:{token.GetEffectivePower()}/{token.GetEffectiveToughness()}:"
                        + $"{string.Join(',', CardColors.GetColors(token)).ToLowerInvariant()}:{CombatAbilities.HasFlying(token)}:"
                        + $"{token.Owner?.Name}:{token.Controller?.Name}").Order(StringComparer.Ordinal)),
            "Exile Exile Exile|" + string.Join(' ', controllers.Select(owner => $"{name}:{body}:{color}:{flies}:{owner}:{owner}")))
        {
            Chosen = targets,
            Named = targets,
        };
    }
}
