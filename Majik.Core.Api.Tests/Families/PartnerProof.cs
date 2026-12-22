using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The reading on a definition-built legendary creature (CR 702.124a, 702.124h): it has the Partner marker and nothing
/// else, and the deck check accepts it beside another partner as the second commander, which it refuses without the line.
/// </summary>
public sealed class PartnerProof : WholeLineProof<PartnerFamily>
{
    private const string Name = "Partner proof creature";
    private const string Other = "Rograkh, Son of Rohgahh";
    private const string ProblemsKey = "problems";

    protected override CardEntity Host(LineReading node) => new() { Name = Name, TypeLine = "Legendary Creature — Human" };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Creature(Name, "{1}{R}", 2, 2).WithSupertype(CardSupertype.Legendary);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value)
                definition.WithAbility(ability);
        scene.Facts[Name] = scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        var row = new CardEntity
        {
            Name = Name, TypeLine = Host(node).TypeLine, ManaCost = "{1}{R}", ColorIdentity = "[\"R\"]",
            Legalities = new Dictionary<string, string> { ["commander"] = "legal" },
            OracleText = omitLine ? "" : Family.TryRender(node),
        };
        scene.Facts[ProblemsKey] = PartnerGame.Check(new OneCard(row), Name, Other);
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        ((ICard)scene.Facts[Name]!).Abilities.Should().ContainSingle("the reading is one ability: the Partner marker")
            .Which.Should().BeOfType<KeywordAbility>().Which.Keyword.Should().Be("Partner");
        ((IReadOnlyList<Majik.Core.Rules.DeckProblem>)scene.Facts[ProblemsKey]!)
            .Should().BeEmpty("two cards with partner may be a deck's commanders (CR 702.124h)");
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "" };
        yield return node with { Parameters = "that" };
        yield return node with { Parameters = "partner" };
    }

    private sealed class OneCard(CardEntity row) : ICardRepository
    {
        private static readonly ICardRepository Pool = EmbeddedCardRepository.Shared;

        public CardEntity? GetByName(string name) => name == row.Name ? row : Pool.GetByName(name);

        public IReadOnlyList<CardEntity> Search(
            string? q, bool implementedOnly, int limit, IReadOnlyList<string>? colors = null,
            IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) =>
            Pool.Search(q, implementedOnly, limit, colors, types, cmcBuckets);

        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) =>
            names.Select(GetByName).OfType<CardEntity>().ToList();

        public bool IsImplemented(string name) => Pool.IsImplemented(name);

        public void SetImplemented(string name, bool value) => Pool.SetImplemented(name, value);
    }
}
