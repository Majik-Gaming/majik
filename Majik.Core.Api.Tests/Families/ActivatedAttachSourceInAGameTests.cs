using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(ActivatedAttachSourceFamily.FamilyName)]
public sealed class ActivatedAttachSourceInAGameTests
{
    private static readonly ActivatedAttachSourceFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name));
    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task AttachesAtInstantSpeedToTheChosenCreature(string name) => PlayCard(name);

    private static async Task PlayCard(string name)
    {
        using var game = new TestGame();
        var old = (Permanent)game.Place(game.Alice, "Hill Giant");
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var enemy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, name);
        source.AttachTo(old);
        game.SetTurn(game.Bob);

        foreach (var line in Family.LinesOf(name))
        {
            var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(Family.Define(line.Reading)!.Value));
            var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), a => a.Definition == frame);
            var words = Family.TryRender(line.Reading)!;
            var target = words.EndsWith("creature you control.", StringComparison.Ordinal) ? ally : enemy;
            var life = game.Alice.LifeTotal;
            foreach (var cost in frame.Costs.OfType<CostDef.Mana>())
                game.AddMana(game.Alice, KeywordLines.Mana(cost.Cost));
            Assert.True(ability.AttachesSourceToTarget);
            Assert.False(ability.IsSorcerySpeed);
            Assert.True(await game.ActivateAsync(game.Alice, ability, target));
            Assert.Same(old, source.AttachedTo);
            Assert.Equal(life - frame.Costs.OfType<CostDef.Life>().Sum(cost => cost.Amount), game.Alice.LifeTotal);
            await game.ResolveAsync();
            Assert.Same(target, source.AttachedTo);
            Assert.DoesNotContain(source, old.Attachments);
        }
    }

    [Fact]
    public async Task KjeldoranPrideRechecksItsCurrentHostBeforeEachActivation()
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Alice, "Hill Giant");
        var second = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Kjeldoran Pride");
        aura.AttachTo(first);
        var attach = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "4UU");

        Assert.True(await game.ActivateAsync(game.Alice, attach, second));
        await game.ResolveAsync();
        Assert.Same(second, aura.AttachedTo);

        Assert.True(await game.ActivateAsync(game.Alice, attach, first));
        await game.ResolveAsync();
        Assert.Same(first, aura.AttachedTo);
        Assert.DoesNotContain(aura, second.Attachments);
    }

    [Theory]
    [InlineData("source leaves")]
    [InlineData("target changes controller")]
    [InlineData("copy resolves first")]
    public async Task ResolvingMovesOnlyTheOriginalSourceToAStillLegalTarget(string change)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var old = (Permanent)game.Place(game.Alice, "Hill Giant");
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var helm = (Permanent)game.Place(game.Alice, "Horned Helm");
        helm.AttachTo(old);
        var attach = Assert.Single(helm.Abilities.OfType<ActivatedAbility>(), a => a is not EquipActivatedAbility);
        game.AddMana(game.Alice, "GG");
        Assert.True(await game.ActivateAsync(game.Alice, attach, target));

        switch (change)
        {
            case "source leaves":
                game.Leave(helm, ZoneType.Exile);
                using (game.Game.EnterScope())
                    game.Services.Zones.MoveCard(helm, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
                await game.ResolveAsync();
                Assert.Null(helm.AttachedTo);
                break;
            case "target changes controller":
                target.ChangeController(game.Carol);
                await game.ResolveAsync();
                Assert.Same(old, helm.AttachedTo);
                break;
            default:
                OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)game.Services.Stack.Top!,
                    game.Alice, game.Services.EventBus);
                await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
                Assert.Same(target, helm.AttachedTo);
                var timestamp = helm.Timestamp;
                await game.ResolveAsync();
                Assert.Equal(timestamp, helm.Timestamp);
                break;
        }
    }
}
