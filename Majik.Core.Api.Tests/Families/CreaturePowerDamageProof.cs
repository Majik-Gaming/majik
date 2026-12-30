using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The family frame casts a two-target instant and its first target deals one noncombat hit to the second.
/// The family mutations and the omitted line must fail the original hit check.</summary>
public sealed class CreaturePowerDamageProof : WholeLineProof<CreaturePowerDamageFamily>
{
    private const string Fixture = "Creature damage proof";

    public override string PartitionOf(LineReading node) => Family.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Instant", ManaCost = "{G}", Layout = "normal", OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene)
    {
        var excess = node.Parameters == CreaturePowerDamageFamily.TrampleExcess;
        var dealer = (Permanent)scene.Game.Place(scene.You, "Rumbling Baloth");
        scene.Facts["dealer"] = dealer;
        var words = Family.TryRender(node)!;
        scene.Facts["recipient"] = words.EndsWith("to target player.", StringComparison.Ordinal)
            ? scene.Game.Bob
            : scene.Game.Place(scene.Game.Bob, excess ? "Grizzly Bears"
                : words.Contains("with flying", StringComparison.Ordinal) ? "Wall of Air" : "Wall of Stone");
        if (excess) scene.Game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Trample"));
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Instant(Fixture, "{G}");
        if (!omitLine) definition.WithSpell(Family.DefineSpell(node)!);
        var spell = scene.Game.Place(scene.You, (Card)DefinitionBuild.Build(definition.Build(), scene.You), ZoneType.Hand);
        scene.Facts["hits"] = scene.Game.Record<DamageDealtEvent>();
        scene.Game.AddMana(scene.You, "{G}");
        object[] targets = omitLine ? [] : [scene.Facts["dealer"]!, scene.Facts["recipient"]!];
        Assert.True(await scene.Game.CastAsync(scene.You, spell, targets));
        Assert.Empty((List<DamageDealtEvent>)scene.Facts["hits"]!);
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var dealer = (Permanent)scene.Facts["dealer"]!;
        var recipient = scene.Facts["recipient"]!;
        var hits = (List<DamageDealtEvent>)scene.Facts["hits"]!;
        var excess = node.Parameters == CreaturePowerDamageFamily.TrampleExcess;
        Assert.Equal(excess ? 2 : 1, hits.Count);
        var hit = Assert.Single(hits, damage => ReferenceEquals(damage.TargetCard ?? (object?)damage.TargetPlayer, recipient));
        Assert.Same(dealer, hit.SourceCard);
        Assert.Equal((excess ? 2 : 4, DamageType.Ability), (hit.Amount, hit.DamageType));
        if (excess)
        {
            var spill = Assert.Single(hits, damage => ReferenceEquals(damage.TargetPlayer, scene.Game.Bob));
            Assert.Same(dealer, spill.SourceCard);
            Assert.Equal((2, DamageType.Ability), (spill.Amount, spill.DamageType));
            Assert.Equal(ZoneType.Graveyard, ((Permanent)recipient).Zone);
            Assert.Equal(18, scene.Game.Bob.LifeTotal);
        }
        else if (recipient is Permanent permanent)
        {
            Assert.Equal(4, permanent.MarkedDamage);
            Assert.Equal(before.Seats.Select(seat => seat.Life), after.Seats.Select(seat => seat.Life));
        }
        else Assert.Equal(16, scene.Game.Bob.LifeTotal);
        Assert.Equal(0, dealer.MarkedDamage);
        Assert.Contains(Fixture, after[0].Graveyard);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
        new[] { "creature", "any-target", "your-creature-or-planeswalker", "creature-or-planeswalker;fight", "creature-trample-excess;always" }
            .Select(partition => node with { Parameters = partition });
}
