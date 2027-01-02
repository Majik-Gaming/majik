using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>The node proof of "Return [permanents] you control to [their] owner's hand" as a cost.</summary>
public sealed class ReturnPermanentsCostProof : TreeProof<CostDef.ReturnPermanents>, INodeProof<CostDef.ReturnPermanents>
{
    public override string FamilyId => "cost.return-permanents";

    private static readonly CostDef.ReturnPermanents ResolutionPrice = ReturnPermanentsCostFamily.Read(
        new("Return an enchantment to its owner's hand"), resolving: true)!;

    // The pilot's slice holds no such cost, so the pool's cost parts are read here.
    private static readonly Lazy<IReadOnlyList<CostDef.ReturnPermanents>> Printed = new(() =>
    [
        .. FamilyCards.PoolLines().SelectMany(card => card.Lines).Select(line => line.Text)
            .Where(text => text.Contains("Return ", StringComparison.Ordinal) && text.Contains(" owner's hand", StringComparison.Ordinal)
                && text.Contains(':', StringComparison.Ordinal))
            .SelectMany(text => text[..text.IndexOf(':', StringComparison.Ordinal)].Split(", ")).Distinct(StringComparer.Ordinal)
            .Select(part => Majik.Core.CardText.Grammar.Engine.Start()
                .Read<CostDef>(Majik.Core.CardText.NodeKind.Cost, new(part)))
            .OfType<CostDef.ReturnPermanents>().Distinct().OrderBy(cost => cost.Object, StringComparer.Ordinal),
    ]);

    public override IEnumerable<CostDef.ReturnPermanents> PoolReadings => Printed.Value;

    IEnumerable<CostDef.ReturnPermanents> INodeProof<CostDef.ReturnPermanents>.Cases => [.. Cases, ResolutionPrice];

    public override ActivatedAbilityDef Wrap(CostDef.ReturnPermanents node) => Ability([node], [], PumpThis);

    public override IEnumerable<CostDef.ReturnPermanents> Mutations(CostDef.ReturnPermanents node)
    {
        if (!node.YouControl)
        {
            yield return new(node.Count, node.Noun, youControl: true);
            yield break;
        }

        // One more of the same noun, and another kind of permanent.
        var noun = node.Noun[(node.Noun.IndexOf(' ', StringComparison.Ordinal) + 1)..];
        var one = node.Count == 1 ? noun : noun.TrimEnd('s');
        if (node.Count < 10) yield return new(node.Count + 1, $"{CostDef.TapPermanents.CountWords[node.Count]} {one}s");
        yield return new(node.Count, node.Count == 1 ? "an enchantment" : $"{CostDef.TapPermanents.CountWords[node.Count - 1]} enchantments");
    }

    private const string OpposingEnchantment = "opposing-enchantment";

    void INodeProof<CostDef.ReturnPermanents>.Arrange(CostDef.ReturnPermanents node, Scene scene)
    {
        if (node.YouControl) Arrange(node, scene);
        else scene.Facts[OpposingEnchantment] = scene.Game.Place(scene.Game.Bob, "Glorious Anthem");
    }

    async Task INodeProof<CostDef.ReturnPermanents>.Play(CostDef.ReturnPermanents node, Scene scene)
    {
        if (!scene.Facts.ContainsKey(OpposingEnchantment))
        {
            await Play(node, scene);
            return;
        }

        var game = scene.Game;
        var you = scene.You;
        var ability = Ability([Pay], [], new EffectDef.MayPay(node, PumpThis));
        var definition = CardDefinition.Creature("Return price fixture", "{1}", 2, 2).WithAbility(ability).Build();
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(definition, you));
        game.AddMana(you, "C");
        game.Script(you).QueueYesNo(true);

        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
    }

    void INodeProof<CostDef.ReturnPermanents>.Check(CostDef.ReturnPermanents node, Scene scene, Snapshot before, Snapshot after)
    {
        if (scene.Facts.TryGetValue(OpposingEnchantment, out var enchantment))
            Assert.Contains(enchantment, scene.Game.Bob.Zones.Hand.GetCards());
        else
            Check(node, scene, before, after);
    }
}
