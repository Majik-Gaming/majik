using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The family frame casts a two-target instant and its first target deals one noncombat hit to the second.
/// The family mutations and the omitted line must fail the original hit check.</summary>
public sealed class CreaturePowerDamageProof : WholeLineProof<CreaturePowerDamageFamily>
{
    private const string Fixture = "Creature damage proof";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Instant", ManaCost = "{G}", Layout = "normal", OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["dealer"] = scene.Game.Place(scene.You, "Rumbling Baloth");
        scene.Facts["recipient"] = scene.Game.Place(scene.Game.Bob, "Wall of Stone");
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
        var recipient = (Permanent)scene.Facts["recipient"]!;
        var hit = Assert.Single((List<DamageDealtEvent>)scene.Facts["hits"]!);
        Assert.Same(dealer, hit.SourceCard);
        Assert.Same(recipient, hit.TargetCard);
        Assert.Equal((4, DamageType.Ability), (hit.Amount, hit.DamageType));
        Assert.Equal(4, recipient.MarkedDamage);
        Assert.Equal(0, dealer.MarkedDamage);
        Assert.Contains(Fixture, after[0].Graveyard);
        Assert.Equal(before.Seats.Select(seat => seat.Life), after.Seats.Select(seat => seat.Life));
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
        new[] { "creature", "any-target", "your-creature-or-planeswalker", "creature-or-planeswalker;fight" }
            .Select(partition => node with { Parameters = partition });
}
