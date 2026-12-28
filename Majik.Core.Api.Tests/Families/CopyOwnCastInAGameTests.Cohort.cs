using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CopyOwnCastInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryPrintedSelfCastCopyLinePlaysWhileItsCardStaysRefused(int seats)
    {
        var cohort = AbilityCatalog.Pool()
            .Where(card => card.OracleText?.Contains(Line, StringComparison.Ordinal) == true)
            .Where(card => PrintedLines.Of(card).Any(line => LineText.Bare(line.Text) == Line))
            .OrderBy(card => card.Name, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "Brass Knuckles", "Combadge", "Starfleet Communicator" }, cohort.Select(card => card.Name));

        foreach (var row in cohort)
        {
            var result = DefinitionGenerator.Generate(row);
            Assert.Null(result.Card);
            Assert.StartsWith("line 2 is not read whole", Assert.Single(result.Refusals));
            Assert.False(row.IsImplemented);

            // Play the two writable lines together. The omitted line keeps the actual card out of strict games.
            var lines = PrintedLines.Of(row);
            var fixture = new CardEntity
            {
                Name = "Fixture " + row.Name, Layout = row.Layout, ManaCost = row.ManaCost, TypeLine = row.TypeLine,
                OracleText = string.Join('\n', lines.Where(line => line.Number is 1 or 3).Select(line => line.RecordText)),
            };
            var generated = DefinitionGenerator.Generate(fixture);
            Assert.Empty(generated.Refusals);
            var definition = Assert.IsType<GeneratedCard>(generated.Card);
            Assert.Contains("FunctionsIn = ZoneType.Stack", DefinitionSource.Write(definition));

            using var game = NewGame(seats);
            var wearer = game.Place(game.Alice, "Grizzly Bears");
            var source = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Definition, game.Alice), ZoneType.Hand);
            var copies = game.Record<SpellCopiedEvent>();
            await SelfCastEventGame.Cast(game, game.Alice, source);
            await game.ResolveAsync();

            Assert.Single(copies);
            var token = Assert.Single(Tokens(game.Alice, source.Name));
            var equip = Assert.Single(token.Abilities.OfType<IActivatedAbility>());
            game.AddMana(game.Alice, "2");
            Assert.True(await game.ActivateAsync(game.Alice, equip, wearer));
            await game.ResolveAsync();
            Assert.Same(wearer, token.AttachedTo);
        }
    }
}
