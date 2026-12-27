using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BoundedSpellCopyInAGameTests
{
    [Fact]
    public async Task SavingDuringRetargetKeepsTheBoundedCastAndTheStack()
    {
        const int seed = 57204;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var game = table.Facade;
        var copySpell = table.In(table.Alice, ZoneType.Hand, Fixture);
        var shock = table.In(table.Bob, ZoneType.Hand, "Shock");
        var other = table.In(table.Bob, ZoneType.Hand, "Jace's Ingenuity");
        var casts = new List<string>();
        game.EventBus.Subscribe<SpellCastEvent>(published => casts.Add(published.Spell.Card.Name));
        GameSnapshot? pending = null;
        Guid lowerId = default;
        table.TargetAnswer = _ =>
        {
            if (game.LiveStack.CurrentlyResolving is not Spell { Card: var card } || card != copySpell) return null;
            pending ??= game.SaveSnapshot();
            return new ChooseTargetsCommand([table.Bob.Id]);
        };

        await table.RunAsync(prompt =>
        {
            if (other.Zone != ZoneType.Stack || prompt.LegalActions?.CastableCardIds.Contains(copySpell.InstanceId) != true)
                return null;
            lowerId = game.LiveStack.GetAll().OfType<Spell>().Single(spell => spell.Card == shock).Id;
            table.PreferTargets.Insert(0, lowerId);
            return LiveTable.Cast(copySpell);
        }, prompt =>
        {
            if (prompt.LegalActions?.CastableCardIds.Contains(shock.InstanceId) == true)
            {
                table.PreferTargets.Insert(0, table.Alice.Id);
                return LiveTable.Cast(shock);
            }
            return shock.Zone == ZoneType.Stack && prompt.LegalActions?.CastableCardIds.Contains(other.InstanceId) == true
                ? LiveTable.Cast(other) : null;
        });

        table.Problems.Should().BeEmpty();
        pending.Should().NotBeNull("the retarget prompt follows these casts: {0}", string.Join(", ", casts));
        game.Alice.LifeTotal.Should().Be(18);
        game.Bob.LifeTotal.Should().Be(18);
        using var restored = await Replay(pending!);
        restored.LiveStack.CurrentlyResolving.Should().BeOfType<Spell>().Which.Card.Name.Should().Be(Fixture);
        restored.LiveStack.GetAll().OfType<Spell>().Select(spell => spell.Card.Name).Should().Equal("Shock", "Jace's Ingenuity");
        restored.LiveStack.GetAll().OfType<Spell>().First().Id.Should().Be(lowerId);
        using var finished = await Replay(game.SaveSnapshot());
        StateFingerprint.Of(finished.Seats, finished.LiveStack, finished.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount));

        static LiveTable Position()
        {
            var row = LiveTable.Create(new Seat(Battlefield: ["Island", "Mountain"]),
                new Seat(Hand: ["Shock", "Jace's Ingenuity"], Battlefield: ["Mountain", "Island", "Island", "Island", "Island", "Island"]));
            var face = DefinitionGenerator.Generate(ExpansionFace()).Card!.Definition;
            row.Facade.Game.Place(row.Alice, DefinitionBuild.Build(face, row.Alice), ZoneType.Hand);
            row.Seed = seed;
            row.KeepOpeningHands = true;
            return row;
        }

        static async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
        }
    }
}
