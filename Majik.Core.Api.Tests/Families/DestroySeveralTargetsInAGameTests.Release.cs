using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DestroySeveralTargetsInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(DestroySeveralTargetsFamily.FamilyName);

    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryPrintedTargetGetsItsOwnDeclarationAndRecheck(string name) => Play(name);

    private static async Task Play(string name)
    {
        var types = Assert.Single(Family.LinesOf(name)).Parameters.Split(';');
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var mana = SpellLines.Mana(row.ManaCost);

        // CR 115.3, 608.2b: independently legal declarations, then independently legal recipients
        // at resolution. A slot no longer legal cannot stop a legal one or act on a new incarnation.
        foreach (var gone in new[] { Array.Empty<int>(), new[] { 0 }, new[] { types.Length - 1 }, Enumerable.Range(0, types.Length).ToArray() })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var caster = game.Players[^1];
            game.SetTurn(caster);
            var targets = new List<Permanent>();
            foreach (var type in types)
                targets.Add(await DestroyTargetLinesInAGameTests.Arrive(game, game.Alice, DestroyTargetLinesInAGameTests.Example[type]));
            var decoy = await DestroyTargetLinesInAGameTests.Arrive(game, game.Alice,
                DestroyTargetLinesInAGameTests.Example[DestroyTargetLinesInAGameTests.Types.First(type => !types.Contains(type))]);

            var spell = await ScenarioKit.Cast(game, caster, name, mana, [.. targets]);
            game.Script(caster).TargetRequestsSeen.Select(request => request.Description)
                .Should().Equal(types.Select(type => "target " + type));
            game.Script(caster).TargetRequestsSeen.Should().OnlyContain(request => !request.LegalCandidates.Contains(decoy));
            foreach (var index in gone) game.Leave(targets[index], ZoneType.Exile);
            var countered = game.Record<SpellCounteredEvent>();

            await game.ResolveAsync();

            for (var index = 0; index < targets.Count; index++)
                Assert.Equal(gone.Contains(index) ? ZoneType.Exile : ZoneType.Graveyard, targets[index].Zone);
            Assert.Equal(gone.Length == types.Length, countered.Any(item => item.Reason == SpellCounterReason.AllTargetsIllegal));
            Assert.True(decoy.IsPresentOnBattlefield);
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
        }

        // An object satisfying two printed descriptions may fill both slots (CR 115.3).
        if (types.Length != 2) return;
        using var overlapGame = Table.New(Variant.Plain, ScenarioKit.Library);
        var first = await DestroyTargetLinesInAGameTests.Arrive(overlapGame, overlapGame.Bob, DestroyTargetLinesInAGameTests.Example[types[0]]);
        var otherType = Enum.Parse<CardType>(types[1], ignoreCase: true);
        overlapGame.Services.Effects.Register(TypeEffects.AddType(first, otherType));
        await ScenarioKit.Cast(overlapGame, overlapGame.Alice, name, mana, first, first);
        await overlapGame.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, first.Zone);
    }
}
