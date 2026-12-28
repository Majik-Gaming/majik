using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryHasteInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SpellsAndActivationsUseTheSameSingleEntry(int seats, bool spell)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var chosen = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var words = Entry + " tapped" + Haste + " until end of turn.";
        game.Script(you).QueueFromHand(chosen);
        game.AddMana(you, "R");

        if (spell)
        {
            var family = new InstructionSpellFamily();
            var row = new CardEntity { Name = "Haste Spell Fixture", TypeLine = "Instant", ManaCost = "{R}", OracleText = words };
            var reading = Assert.IsType<LineReading>(family.Read(row, words));
            var frame = Assert.IsType<SpellDef>(family.DefineSpell(reading));
            var built = DefinitionBuild.Build(CardDefinition.Instant(row.Name, "{R}").WithSpell(frame).Build(), you);
            Assert.True(await game.CastAsync(you, game.Place(you, built, ZoneType.Hand)));
        }
        else
        {
            var family = new SimpleActivationFamily();
            var line = "{R}: " + words;
            var row = new CardEntity { Name = "Haste Activation Fixture", TypeLine = "Enchantment", OracleText = line };
            var reading = Assert.IsType<LineReading>(family.Read(row, line));
            var frame = Assert.IsType<ActivatedAbilityDef>(family.From(reading));
            var definition = CardDefinition.Enchantment(row.Name, "{1}").WithAbility(frame).Build();
            var source = game.Place(you, DefinitionBuild.Build(definition, you));
            Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        }

        await game.ResolveAsync();

        Assert.True(chosen.IsPresentOnBattlefield);
        Assert.True(chosen.IsTapped);
        Assert.True(chosen.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsPreferImmediatePressureToTheMoreExpensiveDefender(int seats, bool shipped)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var defender = CardDefinition.Creature("Expensive Defender Fixture", "{12}", 0, 8)
            .WithAbility(new AbilityDef.Keyword("Defender")).Build();
        var costly = game.Place(you, DefinitionBuild.Build(defender, you), ZoneType.Hand);
        var attacker = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        PlaceWatcher(game, Haste);
        game.SetAgent(you, shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent());
        game.Enter(you, "Forest");

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, costly.Zone);
        Assert.True(attacker.IsPresentOnBattlefield);
        Assert.True(attacker.HasEffectiveKeyword("Haste"));
    }
}
