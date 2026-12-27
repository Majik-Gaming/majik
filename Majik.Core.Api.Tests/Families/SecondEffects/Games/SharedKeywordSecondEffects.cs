using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class SharedKeywordSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games
    {
        get
        {
            const string name = "Concerted Effort";
            var card = EmbeddedCardRepository.Shared.GetByName(name)!;
            var family = new TriggeredLineFamily();
            var reading = family.Read(card, PrintedLines.Of(card).Single(line => line.Number == 1))!;
            yield return new(new("triggered", "operand/shared keywords", "Abilities", ReadTime.Resolve),
                name, family.Cite(reading), "ability[0].Effect", TriggeredLineFamily.Frame(reading)!.Effect,
                typeof(PrintedSharedKeywordsInAGameTests),
                nameof(PrintedSharedKeywordsInAGameTests.TwoFiringsReadTheirOwnBoardsAfterOneSourceIsStolenAndTheOtherLeaves),
                [4], ["Grizzly Bears", "Colossal Dreadmaw", "Silver Knight"]);
        }
    }
}
