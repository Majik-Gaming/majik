using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Each printed "event, if it is ..., it becomes ..." line, played from its words: what leaves the permanent as it
/// was, what changes it, and what it is then (CR 205.1a, 603.4, 603.8, 613).</summary>
[Trait("NotAGuard", "plays the printed lines that change a permanent for good in real games")]
public sealed partial class LastingFormInAGameTests
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = LastingFormPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [SlicedTheory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingChangesItsSourceOnItsOwnEventOnly(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [SlicedTheory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheLastOfTwoOpponentsCausesTheSameChange(LineReading reading)
    {
        using var game = new TestGame(carol: new());
        var printed = Printed.Of(reading);
        var source = Place(game, game.Alice, TriggeredLineFamily.Frame(reading)!, printed);
        await printed.Play(game, game.Alice, source);
    }

    [SlicedTheory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task AStolenSourceAsksAboutItsNewController(LineReading reading)
    {
        using var game = new TestGame(carol: new());
        var printed = Printed.Of(reading);
        var source = Place(game, game.Alice, TriggeredLineFamily.Frame(reading)!, printed);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        await printed.Play(game, game.Bob, source);
    }

    // CR 400.7: the ability waits on the stack while its source leaves and returns; the new object is as printed.
    [Theory]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    [InlineData("Opal Caryatid", "Grizzly Bears", "1G")]
    [InlineData("Opal Titan", "Grizzly Bears", "1G")]
    [InlineData("Veiled Sentry", "Grizzly Bears", "1G")]
    public async Task ASourceThatLeftAndReturnedIsNotChanged(string name, string spell, string mana)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, spell, ZoneType.Hand);
        game.AddMana(game.Bob, mana);
        Assert.True(await game.CastAsync(game.Bob, card));
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(
            game.Alice, game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context()));

        game.Leave(source, ZoneType.Exile);
        var returned = (Permanent)game.Place(game.Alice, name);
        await game.ResolveAsync();

        Assert.Equal([CardType.Enchantment], CurrentCharacteristics.Types(returned));
    }

    // CR 614.6: a creature exiled instead of put into the graveyard was never put there.
    [Theory]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACreatureExiledInsteadOfDyingDoesNotWakeTheSkirge(bool replaced)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Lurking Skirge");
        if (replaced) game.Place(game.Alice, "Rest in Peace");
        var dying = game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.AddMana(game.Alice, "1BB");
        Assert.True(await game.CastAsync(game.Alice, murder, dying));
        await game.ResolveAsync();

        Assert.Equal([replaced ? CardType.Enchantment : CardType.Creature], CurrentCharacteristics.Types(source));
    }

    // CR 707.2: a copy of the sleeping card has the printed ability, and each changes for itself.
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACopyOfTheEnchantmentWakesBesideIt()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Opal Caryatid");
        game.SetTurn(game.Alice);
        var copier = (Permanent)game.Place(game.Alice, "Copy Enchantment", ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        game.Script(game.Alice).QueueFromPile(source);
        Assert.True(await game.CastAsync(game.Alice, copier));
        await game.ResolveAsync();
        game.SetTurn(game.Bob);
        var bears = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Bob, "1G");
        Assert.True(await game.CastAsync(game.Bob, bears));
        await game.ResolveAsync();

        Assert.Equal([CardType.Creature], CurrentCharacteristics.Types(source));
        Assert.Equal([CardType.Creature], CurrentCharacteristics.Types(copier));
    }

    private static Permanent Place(TestGame game, Player owner, TriggeredAbilityDef? frame, Printed printed)
    {
        printed.Stage(game);
        var fixture = CardDefinition.Enchantment("Form fixture", "{1}");
        if (frame is not null) fixture.WithAbility(frame);
        var source = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(fixture.Build(), owner));
        if (printed.AsksACreature) InstructionGame.Wake(game, source);
        return source;
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading reading, TriggeredAbilityDef? frame)
        {
            var printed = Printed.Of(reading);
            return printed.Play(game, game.Alice, Place(game, game.Alice, frame, printed));
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var reading = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card)
                .Select(found => found.Reading).Distinct(), found => found.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal)
                    && found.Parameters.Contains("if ~ is an enchantment", StringComparison.Ordinal)
                    || found.Parameters.Contains("if this permanent is an enchantment", StringComparison.Ordinal));
            var printed = Printed.Of(reading);
            printed.Stage(game);
            return printed.Play(game, table.You, table.Put(card));
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            foreach (var (from, to) in new[]
            {
                ("an opponent casts", "you cast"), ("creature spell", "instant spell"), ("instant spell", "creature spell"),
                ("artifact spell", "creature spell"), ("enchantment spell", "artifact spell"), (" with flying^", "^"),
                ("an opponent plays a nonbasic land", "an opponent plays a land"), ("an opponent plays a land", "you play a land"),
                ("you play a land", "an opponent plays a land"), ("an opponent controls", "you control"),
                ("power 4 or greater", "power 3 or greater"), ("power 4 or greater", "power 5 or greater"),
                ("an opponent has", "you have"), ("you have", "an opponent has"), ("10 or less", "11 or less"),
                ("10 or less", "9 or less"), ("a player has no cards", "you have no cards"),
                ("an opponent's graveyard", "your graveyard"), ("Beast creature", "Bird creature"), ("Soldier creature", "Bird creature"),
                ("with flying.", "with trample."), ("with reach", "with flying"), ("with trample", "with reach"),
                ("with first strike", "with double strike"), ("and vigilance", "and haste"), ("protection from red", "protection from black"),
            })
                if (line.Contains(from, StringComparison.Ordinal))
                    yield return line.Replace(from, to, StringComparison.Ordinal);
            if (Size().Match(line) is { Success: true } size)
                yield return line.Replace(size.Value,
                    $"{int.Parse(size.Groups["p"].ValueSpan, CultureInfo.InvariantCulture) + 1}/{size.Groups["t"].Value} ",
                    StringComparison.Ordinal);
        }
    }

    [GeneratedRegex(@"(?<p>[0-9]+)/(?<t>[0-9]+) ")]
    private static partial Regex Size();

    /// <summary>One line, read here from its words and not from the engine's reading of it.</summary>
    private sealed partial record Printed(string Head, bool AsksACreature, string Form)
    {
        [GeneratedRegex(@"^(?<head>When(?:ever)? [^,]+), if (?:~|this permanent) is (?<is>an enchantment|a creature), "
            + @"(?:it|~|this permanent|this enchantment) becomes (?<form>.+?)\.?$")]
        private static partial Regex Line();

        [GeneratedRegex(@"^an? (?:(?<p>[0-9]+)/(?<t>[0-9]+) )?(?<types>[A-Za-z ]+?) creature"
            + @"(?<mana> with power and toughness each equal to that spell's mana value)?(?: with (?<with>.+))?$")]
        private static partial Regex Creature();

        internal static Printed Of(LineReading reading)
        {
            var words = reading.Parameters[(Partition.Length + 1)..].Replace('^', ',');
            var match = Line().Match(words);
            Assert.True(match.Success, $"These games cannot play '{words}'.");
            return new(match.Groups["head"].Value, match.Groups["is"].Value == "a creature", match.Groups["form"].Value);
        }

        private const string EmptyHand = "When a player has no cards in hand";

        /// <summary>A state that holds triggers at once (CR 603.8), so every hand has a card before the source is put out.
        /// </summary>
        internal void Stage(TestGame game)
        {
            if (Head != EmptyHand) return;
            foreach (var player in game.Players) game.Place(player, "Wastes", ZoneType.Hand);
        }

        /// <summary>Causes what the head says for <paramref name="you"/>, its near misses first, and checks the source
        /// after each.</summary>
        internal async Task Play(TestGame game, Player you, Permanent source)
        {
            var foe = game.Players.Last(player => player != you);
            var before = CurrentCharacteristics.Types(source).ToArray();
            void Unchanged() => Assert.Equal(before, CurrentCharacteristics.Types(source));
            Card? spell = null;

            async Task<Card> Cast(Player caster, string name, params object[] targets)
            {
                game.SetTurn(caster);
                var card = game.Place(caster, name, ZoneType.Hand);
                game.AddMana(caster, card.ManaCost);
                Assert.True(await game.CastAsync(caster, card, targets), name);
                await game.ResolveAsync();
                return card;
            }

            async Task Land(Player player, string name)
            {
                game.SetTurn(player);
                game.Services.LandDrops.SetMaxLandDropsThisTurn(player, 9);
                var land = game.Place(player, name, ZoneType.Hand);
                Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(land)), name);
                await game.ResolveAsync();
            }

            async Task Enter(Player player, string name)
            {
                await game.EnterAsync(player, name);
                await game.ResolveAsync();
            }

            if (Head.Contains(" casts ", StringComparison.Ordinal))
            {
                var (matching, miss) = Head[(Head.IndexOf(" casts ", StringComparison.Ordinal) + 7)..] switch
                {
                    "an enchantment spell" => ("Leyline of Sanctity", "Grizzly Bears"),
                    "an instant spell" => ("Fog", "Grizzly Bears"),
                    "an artifact spell" => ("Sol Ring", "Grizzly Bears"),
                    "a creature spell" => ("Watchwolf", "Fog"),
                    "a creature spell with flying" => ("Storm Crow", "Grizzly Bears"),
                    "a spell" => ("Fog", null),
                    var other => throw new NotSupportedException($"These games cast no '{other}'."),
                };
                await Cast(you, matching);
                Unchanged();
                if (miss is not null) await Cast(foe, miss);
                Unchanged();
                spell = await Cast(foe, matching);
            }
            else if (Head == "When an opponent plays a nonbasic land")
            {
                await Land(you, "City of Traitors");
                await Land(foe, "Forest");
                await Enter(foe, "Ghost Quarter");
                Unchanged();
                await Land(foe, "City of Traitors");
            }
            else if (Head is "Whenever an opponent plays a land" or "Whenever you play a land")
            {
                var (player, other) = Head.Contains("you play", StringComparison.Ordinal) ? (you, foe) : (foe, you);
                await Land(other, "Forest");
                await Enter(player, "Forest");
                Unchanged();
                await Land(player, "Forest");
            }
            else if (Head == "When an opponent controls a creature with power 4 or greater")
            {
                await Enter(you, "Serra Angel");
                await Enter(foe, "Hill Giant");
                Unchanged();
                await Enter(foe, "Serra Angel");
            }
            else if (Head is "When an opponent has 10 or less life" or "When you have 10 or less life")
            {
                var (low, other) = Head.Contains("you have", StringComparison.Ordinal) ? (you, foe) : (foe, you);
                foreach (var target in new[] { other, other, other, other, low, low, low })
                    await Cast(you, "Lightning Bolt", target);
                Assert.Equal(11, low.LifeTotal);
                Unchanged();
                await Cast(you, "Lava Dart", low);
            }
            else if (Head == EmptyHand)
            {
                await game.ResolveAsync();
                Unchanged();
                game.SetTurn(foe);
                Assert.True(await game.ActAsync(foe, new PriorityAction.PlayLand(Assert.Single(foe.Zones.Hand.CardsView))));
                await game.ResolveAsync();
            }
            else if (Head == "When a creature is put into an opponent's graveyard from the battlefield")
            {
                var mine = game.Place(you, "Grizzly Bears");
                var theirs = game.Place(foe, "Grizzly Bears");
                await Cast(you, "Murder", mine);
                Unchanged();
                await Cast(you, "Murder", theirs);
            }
            else
            {
                throw new NotSupportedException($"These games cause no '{Head}'.");
            }

            Check(game, you, foe, source, spell);
        }

        private void Check(TestGame game, Player you, Player foe, Permanent source, Card? spell)
        {
            if (Form == "an enchantment")
            {
                Assert.Equal([CardType.Enchantment], CurrentCharacteristics.Types(source));
                Assert.Empty(CurrentCharacteristics.Subtypes(source));
                return;
            }

            var form = Creature().Match(Form);
            Assert.True(form.Success, $"These games cannot check '{Form}'.");
            Assert.Equal([CardType.Creature], CurrentCharacteristics.Types(source));
            Assert.Equal(form.Groups["types"].Value.Split(' ').Select(Enum.Parse<CardSubtype>).Order(),
                CurrentCharacteristics.Subtypes(source).Order());
            var size = form.Groups["mana"].Success ? (CurrentCharacteristics.ManaValue(spell!), CurrentCharacteristics.ManaValue(spell!))
                : (int.Parse(form.Groups["p"].ValueSpan, CultureInfo.InvariantCulture),
                    int.Parse(form.Groups["t"].ValueSpan, CultureInfo.InvariantCulture));
            Assert.Equal(size, (source.GetEffectivePower(), source.GetEffectiveToughness()));

            var with = form.Groups["with"].Value;
            var quoted = with.StartsWith('"');
            var abilities = quoted || with.Length == 0 ? [] : with.Split(" and ");
            foreach (var keyword in new[] { "flying", "trample", "reach", "first strike", "double strike", "vigilance", "haste" })
                Assert.Equal(abilities.Contains(keyword), CombatAbilities.HasKeyword(source, SliceInfo.Sentence(keyword)));
            foreach (var color in Enum.GetValues<ManaColor>())
                Assert.Equal(
                    abilities.Contains($"protection from {color.ToString().ToLowerInvariant()}")
                    || abilities.Contains("protection from each of that spell's colors") && CurrentCharacteristics.Colors(spell!).Contains(color),
                    Protection.HasProtectionFromColor(source, color));

            if (!quoted) return;
            Assert.Equal("\"This creature can't attack unless defending player controls an Island.\"", with);
            game.SetTurn(you, turn: 3);
            source.ClearSummoningSickness();
            Assert.DoesNotContain(source, CombatDeclarationRules.EligibleAttackers(you, game.Players, game.Services.Effects));
            game.Place(foe, "Island");
            Assert.Contains(source, CombatDeclarationRules.EligibleAttackers(you, game.Players, game.Services.Effects));
        }
    }
}
