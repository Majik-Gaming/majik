using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 613.8a–c. A group that adds a creature type waits for the effect that makes its
/// recipient a creature. That does not move its timestamp in layer 7b (CR 613.6–7).
/// Play both orders through the live service, including when the only group part is a type.
/// </summary>
[Trait("Category", "Guard")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each animation with a group effect in both timestamp orders, which playing one card alone does not show")]
public sealed class StaticBaseAndTypeDependencyInAGameTests
{
    private const string Stone = "Hivestone";
    private const string Kudo = "Kudo, King Among Bears";
    private const string Giants = "Raised by Giants";
    private const string Archon = "Harmonious Archon";
    private const string Godhead = "Godhead of Awe";

    private static readonly Regex Animation = new(
        @"^(?<cost>(?:\{[0-9A-Z]+\})+): (?:Until end of turn, )?[Tt]his (?:land|artifact) becomes a (?<p>\d+)/(?<t>\d+) .*creature",
        RegexOptions.CultureInvariant);

    // Spellings from the pool, independent of the definition reader. Crew and station
    // have no mana cost and use the permanent's printed power and toughness box.
    public static TheoryData<string, string> Pairs()
    {
        var cases = new TheoryData<string, string>();
        foreach (var card in AbilityCatalog.Pool())
        {
            if (card.IsAnotherPrinting || card.OracleText is null) continue;
            foreach (var line in card.OracleText.Split('\n'))
            {
                if (!line.StartsWith("Crew ", StringComparison.Ordinal)
                    && !line.StartsWith("Station (", StringComparison.Ordinal) && !Animation.IsMatch(line)) continue;
                // CR 722.2b. A Planet has no power and toughness box, so its station never makes it a creature.
                if (line.StartsWith("Station (", StringComparison.Ordinal) && card.Power is null) break;
                if (CardImplementation.RefusalOf(card.Name) is not null) break;
                foreach (var group in new[] { Stone, Kudo, Godhead, Archon }) cases.Add(card.Name, group);
                // CR 903.3. A legendary Vehicle or a legendary Spacecraft with a box can itself be a commander.
                if (card.TypeLine.Contains("Legendary", StringComparison.Ordinal)
                    && (card.TypeLine.Contains("Vehicle", StringComparison.Ordinal)
                        || card.TypeLine.Contains("Spacecraft", StringComparison.Ordinal))) cases.Add(card.Name, Giants);
                break;
            }
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task Rule613_8_AnAnimationChangesTheGroupInEitherOrder(string name, string group)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var animation = card.OracleText!.Split('\n').Select(line => Animation.Match(line)).FirstOrDefault(m => m.Success);
        var station = NamedCardFactory.DefinitionOf(name)?.Faces[0].Abilities.OfType<StationSymbolDef>()
            .FirstOrDefault(symbol => symbol.Creature is not null);
        foreach (var groupFirst in new[] { true, false })
        {
            using var game = GameWithCommander(group == Giants ? name : "Ghalta, Primal Hunger");
            var you = game.Alice;
            if (groupFirst) game.Place(you, group);
            var target = Put(game, name, group);
            CountedSizeGame.BalanceLifePenalty(card, target);
            CurrentCharacteristics.IsCreature(target).Should().BeFalse();
            // CR 205.3m, 702.73a. A kindred artifact with changeling already has all creature types.
            var types = CurrentCharacteristics.Subtypes(target).ToArray();

            if (station is not null)
                target.Counters.Add(CounterType.Charge, station.Counters);
            else
            {
                var abilities = target.Abilities.OfType<ActivatedAbility>().ToList();
                ActivatedAbility activate;
                if (animation is null)
                {
                    var crew = CrewLinesInAGameTests.Family.LinesOf(name).Single();
                    var power = int.Parse(crew.Parameters, CultureInfo.InvariantCulture);
                    for (var i = 0; i < power; i++) game.Place(you, "Eager Cadet");
                    activate = abilities.Single(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true);
                }
                else
                {
                    CombatRestrictionGames.PayMana(game, you, animation.Groups["cost"].Value);
                    activate = abilities.Count == 1 ? abilities[0]
                        : abilities.Single(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.AnimateSelf or EffectDef.Sequence });
                }
                (await game.ActivateAsync(you, activate)).Should().BeTrue();
                await game.ResolveAsync();
            }

            CurrentCharacteristics.IsCreature(target).Should().BeTrue();
            var (powerText, toughnessText) = animation is null ? (card.Power!, card.Toughness!)
                : (animation.Groups["p"].Value, animation.Groups["t"].Value);
            var powerBox = int.Parse(powerText, CultureInfo.InvariantCulture);
            var toughnessBox = int.Parse(toughnessText, CultureInfo.InvariantCulture);
            if (!groupFirst) game.Place(you, group);
            CheckType(target, group);
            // Crew adds only a card type (CR 702.122a). The others set a base in 7b.
            var crewed = animation is null && station is null;
            var groupSize = crewed || !groupFirst ? Size(group, target) : null;
            var (powerBonus, toughnessBonus) = StationSymbolBonuses.For(game, target, target);
            Stats(target).Should().Be(((groupSize ?? powerBox) + powerBonus, (groupSize ?? toughnessBox) + toughnessBonus));

            if (station is not null) target.Counters.Remove(CounterType.Charge);
            else game.Services.Effects.ExpireEndOfTurn();
            CurrentCharacteristics.IsCreature(target).Should().BeFalse();
            CurrentCharacteristics.Subtypes(target).Should().BeEquivalentTo(types);
        }
    }

    private static TestGame GameWithCommander(string name)
    {
        var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library, Commanders: [name]),
            bob: new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]), format: GameFormat.Commander);
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent Put(TestGame game, string name, string group) =>
        group == Giants ? PutCommander(game) : (Permanent)game.Place(game.Alice, name);

    private static Permanent PutCommander(TestGame game)
    {
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        game.MoveOntoBattlefield(game.Alice, commander);
        return commander;
    }

    private static (int, int) Stats(Permanent target) => (target.GetEffectivePower(), target.GetEffectiveToughness());

    private static int? Size(string group, Permanent target) => group switch
    {
        Godhead => 1,
        Kudo => 2,
        Archon when !CurrentCharacteristics.HasSubtype(target, CardSubtype.Archon) => 3,
        Giants => 10,
        _ => null,
    };

    private static void CheckType(Permanent target, string group, bool included = true)
    {
        CardSubtype? type = group switch
        {
            Stone => CardSubtype.Sliver,
            Kudo => CardSubtype.Bear,
            Giants => CardSubtype.Giant,
            _ => null,
        };
        if (type is { } added) CurrentCharacteristics.HasSubtype(target, added).Should().Be(included, $"{group} on {target.Name}");
    }

    // CR 613.8a. The change can come from a second permanent, or from a static
    // ability of a God that stops it being a creature until devotion is high enough.
    public static TheoryData<string, string> OtherPairs()
    {
        var cases = new TheoryData<string, string>();
        foreach (var source in new[]
        {
            "Karn, the Great Creator", "Tezzeret's Touch", "Bello, Bard of the Brambles", "Depthshaker Titan",
            "Heliod, Sun-Crowned", "Klothys, God of Destiny", "Kenrith's Transformation", "Goddric, Cloaked Reveler",
            "Llanowar Loamspeaker", "Badgermole Cub",
        })
        {
            foreach (var group in new[] { Stone, Kudo, Godhead, Archon }) cases.Add(source, group);
            if (source is not ("Llanowar Loamspeaker" or "Badgermole Cub")) cases.Add(source, Giants);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(OtherPairs))]
    public async Task Rule613_8_LiveMembershipAndCompetingTypeChanges(string source, string group)
    {
        const string ship = "U.S.S. Defiant, Tough Little Ship";
        var name = source switch
        {
            "Heliod, Sun-Crowned" or "Klothys, God of Destiny" or "Goddric, Cloaked Reveler" => source,
            "Llanowar Loamspeaker" or "Badgermole Cub" => "Forest",
            "Kenrith's Transformation" => "Ghalta, Primal Hunger",
            _ => group == Giants ? ship : "Thran Dynamo",
        };
        foreach (var groupFirst in new[] { true, false })
        {
            using var game = GameWithCommander(group == Giants ? name : "Ghalta, Primal Hunger");
            var you = game.Alice;
            if (groupFirst) game.Place(you, group);
            var target = Put(game, name, group);
            if (name == ship)
            {
                game.Script(you).QueueTargets([]); // Decline the optional destruction on entry.
                await game.ResolveAsync();
            }

            // The effect that animates the permanent may set a competing base in 7b.
            int? otherBase = null;
            switch (source)
            {
                case "Heliod, Sun-Crowned":
                case "Klothys, God of Destiny":
                    // Godhead alone provides five white devotion.
                    if (!groupFirst || group != Godhead || source == "Klothys, God of Destiny")
                    {
                        CurrentCharacteristics.IsCreature(target).Should().BeFalse();
                        CheckType(target, group, false);
                    }
                    for (var i = 0; i < 8; i++)
                        game.Place(you, source == "Heliod, Sun-Crowned" ? "Eager Cadet" : "Llanowar Elves");
                    break;
                case "Goddric, Cloaked Reveler":
                    game.Enter(you, "Memnite");
                    game.Enter(you, "Memnite");
                    CurrentCharacteristics.HasSubtype(target, CardSubtype.Dragon).Should().BeTrue();
                    otherBase = 4;
                    break;
                case "Kenrith's Transformation":
                case "Tezzeret's Touch":
                    var aura = (Permanent)game.Place(you, source);
                    using (game.Game.EnterScope()) aura.AttachTo(target);
                    otherBase = source == "Tezzeret's Touch" ? 5 : 3;
                    break;
                case "Bello, Bard of the Brambles":
                    game.Place(you, source);
                    otherBase = 4;
                    break;
                case "Karn, the Great Creator":
                    var karn = (Planeswalker)game.Place(you, source);
                    var plus = karn.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 1);
                    game.Script(you).QueueTargets([target]);
                    (await game.ActAsync(you, new PriorityAction.ActivateLoyaltyAbility(plus, [target]))).Should().BeTrue();
                    await game.ResolveAsync();
                    otherBase = name == ship ? 6 : 4;
                    break;
                case "Llanowar Loamspeaker":
                    var speaker = (Permanent)game.Place(you, source);
                    speaker.ClearSummoningSickness();
                    (await game.ActivateAsync(you, speaker.Abilities.OfType<ActivatedAbility>().Single(), target)).Should().BeTrue();
                    await game.ResolveAsync();
                    otherBase = 3;
                    break;
                case "Badgermole Cub":
                case "Depthshaker Titan":
                    game.Script(you).QueueTargets([target]);
                    game.Enter(you, source);
                    await game.ResolveAsync();
                    otherBase = source == "Badgermole Cub" ? 0 : 3;
                    break;
            }
            if (!groupFirst) game.Place(you, group);
            CurrentCharacteristics.IsCreature(target).Should().BeTrue();
            // These two replace existing creature types by timestamp (CR 205.1a).
            var replaces = source is "Goddric, Cloaked Reveler" or "Kenrith's Transformation";
            CheckType(target, group, !groupFirst || !replaces);
            var groupBase = Size(group, target);
            var finalBase = groupFirst ? otherBase ?? groupBase : groupBase ?? otherBase;
            if (finalBase is { } size)
            {
                if (source == "Badgermole Cub") size++; // Earthbend's counter in 7c.
                Stats(target).Should().Be((size, size));
            }
        }
    }

    [Theory]
    [InlineData(Stone)]
    [InlineData(Kudo)]
    [InlineData(Godhead)]
    [InlineData(Archon)]
    [InlineData(Giants)]
    public async Task Rule613_7_AResolvingTriggerReplacesTypesUntilCleanup(string group)
    {
        const string name = "Nogi, Draco-Zealot";
        foreach (var groupFirst in new[] { true, false })
        {
            using var game = GameWithCommander(name);
            var you = game.Alice;
            var target = PutCommander(game);
            for (var i = 0; i < 3; i++) game.Place(you, "Thunderbreak Regent");
            if (groupFirst) game.Place(you, group);
            target.ClearSummoningSickness();
            game.Script(you).QueueAttackers(new CombatPlan([new(target, game.Bob)]));
            var seen = false;
            game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
            {
                seen = true;
                if (!groupFirst) game.Place(you, group);
                CurrentCharacteristics.HasSubtype(target, CardSubtype.Dragon).Should().BeTrue();
                CurrentCharacteristics.HasSubtype(target, CardSubtype.Kobold).Should().BeFalse();
                CheckType(target, group, !groupFirst);
                var size = groupFirst ? 5 : Size(group, target) ?? 5;
                Stats(target).Should().Be((size, size));
                return PriorityAction.Pass;
            });
            await game.RunTurnAsync(you);
            seen.Should().BeTrue();
            CurrentCharacteristics.HasSubtype(target, CardSubtype.Dragon).Should().BeFalse();
            CheckType(target, group);
        }
    }

    [Fact]
    public void Rule613_7_EachPairOfGroupsAffectsALaterCommanderInTimestampOrder()
    {
        string[] groups = [Stone, Kudo, Godhead, Archon, Giants];
        foreach (var earlier in groups)
        foreach (var later in groups)
        {
            if (earlier == later) continue;
            const string name = "Ghalta, Primal Hunger";
            using var game = GameWithCommander(name);
            var first = game.Place(game.Alice, earlier);
            var second = game.Place(game.Alice, later);
            var target = PutCommander(game);
            CheckType(target, earlier);
            CheckType(target, later);
            var size = Size(later, target) ?? Size(earlier, target) ?? 12;
            Stats(target).Should().Be((size, size), $"{earlier} then {later}");
            game.Leave(second, ZoneType.Exile);
            CheckType(target, earlier);
            CheckType(target, later, false);
            size = Size(earlier, target) ?? 12;
            Stats(target).Should().Be((size, size));
            game.Leave(first, ZoneType.Exile);
            Stats(target).Should().Be((12, 12));
        }
    }
}
