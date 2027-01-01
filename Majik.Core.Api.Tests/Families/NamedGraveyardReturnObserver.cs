using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class NamedGraveyardReturnObserver
{
    [GeneratedRegex(@"^(?:(?:you may )?return (?<amount>target card|all cards) named (?<name>.+) from your graveyard to (?<to>your hand|the battlefield)|each player returns all cards named (?<everyone>.+) from their graveyard to the battlefield)$")]
    private static partial Regex Printed();

    internal static bool Reads(string words) => Printed().IsMatch(words);

    private readonly Card[] _named;
    private readonly Card[] _bycatch;
    private readonly List<Card> _taken = [];
    private readonly bool _aimed;
    private readonly ZoneType _to;

    internal NamedGraveyardReturnObserver(TestGame game, Player you, string words)
    {
        var printed = Printed().Match(words);
        Assert.True(printed.Success, words);
        var everyone = printed.Groups["everyone"].Success;
        var name = printed.Groups[everyone ? "everyone" : "name"].Value;
        _aimed = printed.Groups["amount"].Value == "target card";
        _to = printed.Groups["to"].Value == "your hand" ? ZoneType.Hand : ZoneType.Battlefield;
        Card Place(Player owner, string printedName) => game.Place(owner,
            (Card)DefinitionBuild.Build(CardDefinition.Artifact(printedName, "").Build(), owner), ZoneType.Graveyard);

        var eligible = game.Players.Where(seat => everyone || seat == you);
        _named = [.. eligible.SelectMany(owner => Enumerable.Range(0, _aimed ? 8 : 2).Select(_ => Place(owner, name)))];
        _bycatch = [.. game.Players.Select(seat => Place(seat, everyone || seat == you ? name + " Witness" : name))];
        if (!_aimed) return;
        game.Script(you).OtherTargets = request =>
        {
            var expected = _named.Where(card => card.Zone == ZoneType.Graveyard && !_taken.Contains(card)).ToHashSet();
            Assert.Equal(expected, request.LegalCandidates.Cast<Card>().Where(card => !_taken.Contains(card)).ToHashSet());
            var chosen = expected.First();
            _taken.Add(chosen);
            return [chosen];
        };
    }

    internal void Check(int firings)
    {
        var moved = firings == 0 ? [] : _aimed ? _taken.TakeLast(firings).ToArray() : _named;
        if (_aimed) Assert.Equal(firings, moved.Length);
        foreach (var card in moved)
        {
            Assert.Equal(_to, card.Zone);
            if (_to == ZoneType.Battlefield) Assert.Same(card.Owner, card.Controller);
        }
        Assert.All(_bycatch.Concat(_named.Except(_aimed ? _taken : moved)), card =>
            Assert.Equal(ZoneType.Graveyard, card.Zone));
    }
}
