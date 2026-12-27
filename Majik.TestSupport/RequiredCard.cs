using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.TestSupport;

/// <summary>Use a card's printed name when a test requires its authored definition or the card it builds.</summary>
public static class RequiredCard
{
    public static CardDefinition Definition(string name) => NamedCardFactory.RequireDefinition(name);

    public static T Build<T>(string name, Player owner) where T : ICard =>
        NamedCardFactory.BuildRequired<T>(name, owner);
}
