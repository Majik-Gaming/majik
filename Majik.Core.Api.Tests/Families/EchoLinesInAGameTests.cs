using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Events;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[CatalogOwner(typeof(EchoKeywordFamily))]
[PlaysFamily("echo")]
[Trait("Category", "Guard")]
public sealed class EchoLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static WholeLineFamily Family => FamilyRegistry.LineFamily("echo");

    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => new CardLineGame(Play);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachCardAsksOnItsFirstUpkeep(string name) => Play(name, Family.LinesOf(name));

    private static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        using var game = Table.New();
        var you = game.Alice;
        var source = Table.Of(game).Put(name);
        var printed = lines.Select(line => LineText.Bare(line.Text)[5..].TrimEnd('.')).ToArray();
        var sacrifice = printed.SingleOrDefault(price => price.StartsWith("Sacrifice ", StringComparison.Ordinal));
        var fodder = sacrifice is null ? null : SacrificePriceFixture.Fund(game, you, sacrifice["Sacrifice ".Length..]);
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        var prices = new List<string>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility
                {
                    KeywordName: "Echo", DefinedEffect: EffectDef.MayPay { Price: var price },
                } trigger && trigger.Source == source)
                prices.Add(Grammar.Engine.Start().Render(NodeKind.Cost, price));
        });

        game.SetTurn(you);
        var questions = new List<string>();
        game.Script(you).OtherDeclarativeYesNoAnswer = question => { questions.Add(question); return true; };
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.AddMana(you, "20WWWWUUUUBBBBRRRRGGGG");
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(printed, prices);
        Assert.Equal(printed.Select(price => $"{name}: {(price == sacrifice ? "s" + price[1..] : "pay " + price)} or sacrifice {name}?"),
            questions);
        if (sacrifice is not null)
        {
            Assert.Equal(SacrificePriceFixture.Count(sacrifice["Sacrifice ".Length..]), sacrificed.Count);
            Assert.All(sacrificed, payment => Assert.Contains(payment.SacrificedCard, fodder!));
        }
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }
}
