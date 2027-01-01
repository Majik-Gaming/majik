using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal static class NamedPermanentWitnesses
{
    internal static string? Name(string subject)
    {
        const string named = " named ";
        var at = subject.IndexOf(named, StringComparison.Ordinal);
        return at < 0 ? null : subject[(at + named.Length)..];
    }

    internal static (Permanent Match, Permanent[] Others) Put(TestGame game, Player you, string name)
    {
        var foe = game.Players.First(seat => seat != you);
        var exact = TurnChangeWords.Put(game, you, name, legendary: false);
        var outside = TurnChangeWords.Put(game, foe, name, legendary: false);
        var similar = TurnChangeWords.Put(game, you, name + " Witness", legendary: false);
        var artifact = (Permanent)game.Place(you, DefinitionBuild.Build(CardDefinition.Artifact(name, "").Build(), you));
        return (exact, [outside, similar, artifact]);
    }
}
