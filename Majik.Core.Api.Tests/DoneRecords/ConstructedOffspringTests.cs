using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedOffspringTests
{
    [Theory]
    [InlineData("missing marker", "no installed Offspring occurrence")]
    [InlineData("wrong marker", "expected Offspring marker cost")]
    [InlineData("extra marker", "unmatched Offspring marker")]
    [InlineData("extra cost", "expected one linked Offspring payment")]
    [InlineData("missing trigger", "no installed Offspring trigger")]
    [InlineData("wrong source", "no installed Offspring trigger")]
    [InlineData("wrong ordinal", "no installed Offspring trigger")]
    [InlineData("wrong price", "no installed Offspring trigger")]
    [InlineData("mislinked predicate", "no installed Offspring trigger")]
    [InlineData("extra trigger", "unmatched Offspring installation")]
    public void TheOccurrenceNeedsItsOwnMarkerCostAndTrigger(string change, string expected)
    {
        const string name = "Prosperous Bandit";
        using var game = new TestGame();
        var card = (Permanent)game.Game.CreateCard(game.Alice, name);
        var row = game.Services.Cards!.GetByName(name)!;
        var line = PrintedLines.Of(row)[1];
        var family = new PrintedOffspringFamily();
        var citation = family.Cite(family.Read(row, line)!);
        var record = new CardRecord(name, CardRecords.TextHash(row),
            [new(0, [], PrintedLines.Of(row)[0].RecordText), new(1, [citation], line.RecordText)]);
        var payment = Assert.Single(PrintedCastCosts.Offspring(card));
        var abilities = card.AbilitiesOfEveryFace;
        var trigger = Assert.Single(abilities.OfType<TriggeredAbility>(), t => t.Program is TriggerProgram.OffspringProgram);
        var marker = Assert.Single(abilities.OfType<KeywordAbility>(), a => a.Keyword == OffspringAbility.Keyword);
        Assert.Empty(Check(abilities, [trigger]).Problems);

        var wrongLink = change switch
        {
            "wrong source" => payment with { PrintedName = "Intrepid Rabbit" },
            "wrong ordinal" or "mislinked predicate" => payment with { Instance = 1 },
            "wrong price" => payment with { Cost = ManaCost.Parse("{U}") },
            _ => payment,
        };
        var other = OffspringAbility.Build(card, game.Alice, wrongLink, restored: null);
        if (change == "mislinked predicate") other.Program = trigger.Program;
        if (change == "extra cost") card.AddPrintedOffspring(payment);
        var installed = change switch
        {
            "missing marker" => abilities.Where(ability => !ReferenceEquals(ability, marker)).ToArray(),
            "wrong marker" => [new KeywordAbility(OffspringAbility.Keyword, card, game.Alice) { Parameter = "{U}" }],
            "extra marker" => [.. abilities, new KeywordAbility(OffspringAbility.Keyword, card, game.Alice) { Parameter = "{U}" }],
            _ => abilities,
        };
        TriggeredAbility[] triggers = change switch
        {
            "missing trigger" => [],
            "extra trigger" => [trigger, other],
            "wrong source" or "wrong ordinal" or "wrong price" or "mislinked predicate" => [other],
            _ => [trigger],
        };
        Assert.Contains(Check(installed, triggers).Problems, problem => problem.Contains(expected, StringComparison.Ordinal));

        TriggerFindings Check(IReadOnlyList<IAbility> markers, IReadOnlyList<TriggeredAbility> live) =>
            ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>(ReferenceEqualityComparer.Instance),
                triggers: live, abilities: markers);
    }
}
