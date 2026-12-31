using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    private const string Control = "you control ";
    private const string AtLeast = "at least ";
    private const string OrMore = " or more ";
    private const string Defends = "defending player controls ";
    private const string SharedType = "creatures that share a creature type";
    private const string OnBattlefield = " on the battlefield";

    private static ObjectFilter? ReadDeclarationCount(string words)
    {
        if (words.StartsWith(Control, StringComparison.Ordinal) && ReadMinimum(words[Control.Length..]) is { } controlled
            && controlled.Noun.StartsWith("other ", StringComparison.Ordinal)
            && DeclarationNoun(controlled.Noun[6..]) is { } other)
            return ObjectFilter.YouControlAtLeast(controlled.Minimum, other & ObjectFilter.Other);
        if (words.StartsWith(Control, StringComparison.Ordinal)
            && ReadControlledPermanentTypes(words[Control.Length..]) is { } pair) return pair;
        if (words.StartsWith("there are ", StringComparison.Ordinal) && words.EndsWith(OnBattlefield, StringComparison.Ordinal)
            && ReadMinimum(words[10..^OnBattlefield.Length]) is { } global && DeclarationNoun(global.Noun) is { } matching)
            return new ObjectFilter.DeclarationBattlefieldCount(matching, global.Minimum);
        if (words.StartsWith("an ", StringComparison.Ordinal) && words.EndsWith(" is" + OnBattlefield, StringComparison.Ordinal)
            && ReadCondition("there is " + words[..^(" is" + OnBattlefield).Length] + OnBattlefield, null) is { } anywhere)
            return anywhere.AsFilter();
        if (words == "a player has no cards in hand")
            return !new ObjectFilter.PlayerCount(new ConditionDef.PlayerCount(ConditionDef.CountSubject.EachPlayer,
                ConditionDef.CountMeasure.Hand, ConditionDef.CountComparison.ACard, 1));
        return null;
    }

    internal static ObjectFilter? ReadCombatPlayer(string words, CardEntity? card, bool forAttack)
    {
        if (words.StartsWith(Defends, StringComparison.Ordinal))
        {
            var objects = words[Defends.Length..];
            var filter = objects == "the most creatures or is tied for the most"
                ? new ObjectFilter.ControlsMostPermanents(CardType.Creature)
                : ReadMinimum(objects) is { Noun: SharedType, Minimum: var count }
                    ? new ObjectFilter.ControlsCreaturesOfOneType(count)
                    : ReadDeclarationCondition(Control + objects, card);
            return filter is null ? null : ObjectFilter.For(PlayerRef.DefendingPlayer, filter);
        }

        const string more = "you control more ";
        var opponent = forAttack ? " than defending player" : " than attacking player";
        if (words.StartsWith(more, StringComparison.Ordinal) && words.EndsWith(opponent, StringComparison.Ordinal)
            && DeclarationNoun(words[more.Length..^opponent.Length]) is ObjectFilter.HasCardType { Type: var type })
            return new ObjectFilter.ControlsMoreThanCombatOpponent(type);
        return null;
    }

    private static (int Minimum, string Noun)? ReadMinimum(string words)
    {
        var leading = words.StartsWith(AtLeast, StringComparison.Ordinal);
        if (leading) words = words[AtLeast.Length..];
        var split = words.IndexOf(leading ? " " : OrMore, StringComparison.Ordinal);
        if (split <= 0) return null;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, words[..split]);
        return count >= 2 ? (count, words[(split + (leading ? 1 : OrMore.Length))..]) : null;
    }

    private static ObjectFilter? DeclarationNoun(string plural) =>
        AffectedGroupFamily.ReadDeclarationGroup(plural, modifiers: true)?.Filter;

    private static ObjectFilter? ReadControlledPermanentTypes(string words)
    {
        var article = words.IndexOf(' ');
        if (article < 0 || AffectedGroupFamily.ReadPermanentTypePair(words[(article + 1)..]) is not { } pair
            || words[..article] != SliceInfo.Article(words[(article + 1)..])) return null;
        return ObjectFilter.YouControlA(pair);
    }
}
