using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[OwnCardRows("The printed attach activations carry the bot's attachment marker and can be activated on an opponent's turn.")]
public sealed class ActivatedAttachSourceInAGameTests
{
    private static readonly SimpleActivationFamily Family = new();
    public static TheoryData<string> Cards() => [.. Family.All()
        .Where(line => Family.PartitionOf(line.Reading) == AttachSourceRow.Partition).Select(line => line.Card).Distinct()];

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

        foreach (var line in Family.LinesOf(name).Where(line => Family.PartitionOf(line.Reading) == AttachSourceRow.Partition))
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

    // CR 608.2b, 608.2h, 701.3b, 702.26d. The recheck reads the Aura of the ability, wherever that Aura or its creature is now.
    [Theory]
    [InlineData("the Aura moves onto the target", "target")]
    [InlineData("the Aura moves elsewhere", "target")]
    [InlineData("the Aura leaves and comes back", "elsewhere")]
    [InlineData("the Aura phases out with its creature", "old")]
    [InlineData("the enchanted creature changes controller", "target")]
    [InlineData("the target phases out", "old")]
    [InlineData("the target leaves and comes back", "old")]
    [InlineData("the target gains protection", "old")]
    public async Task KjeldoranPrideMovesOnlyToACreatureItCanStillEnchant(string change, string expected)
    {
        using var game = new TestGame(carol: new());
        var old = (Permanent)game.Place(game.Alice, "Hill Giant");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var elsewhere = (Permanent)game.Place(game.Carol, "Craw Wurm");
        var aura = (Permanent)game.Place(game.Alice, "Kjeldoran Pride");
        aura.AttachTo(old);
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>()), target));
        switch (change)
        {
            case "the Aura moves onto the target": aura.AttachTo(target); break;
            case "the Aura moves elsewhere": aura.AttachTo(elsewhere); break;
            case "the Aura leaves and comes back":
                game.Leave(aura, ZoneType.Exile);
                game.MoveOntoBattlefield(game.Alice, aura);
                aura.AttachTo(elsewhere);
                break;
            case "the Aura phases out with its creature": PhaseGroups.Apply([old], []); break;
            case "the enchanted creature changes controller": old.ChangeController(game.Carol); break;
            case "the target phases out": PhaseGroups.Apply([target], []); break;
            case "the target leaves and comes back":
                game.Leave(target, ZoneType.Exile);
                game.MoveOntoBattlefield(game.Bob, target);
                break;
            default: target.AddAbility(new ProtectionAbility("white")); break;
        }
        var stamp = aura.Timestamp;

        await game.ResolveAsync();

        if (!old.IsPresentOnBattlefield) PhaseGroups.Apply([], [old]);
        var bearer = expected switch { "target" => target, "old" => old, _ => elsewhere };
        Assert.Same(bearer, aura.AttachedTo);
        if (expected != "target" || change == "the Aura moves onto the target") Assert.Equal(stamp, aura.Timestamp);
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
