using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record TriggeredWords
{
    /// <summary>The words of the line's intervening "if" (CR 603.4), which the game makes true.</summary>
    public string? If { get; init; }
}

/// <summary>
/// The words after "if", read for the games: how many of what "you" must control. <see cref="Arrange"/> makes them true
/// on the line games' board; <see cref="Check"/> asks a reading's condition of boards that just meet and just miss the
/// words, which a condition one stricter or one looser answers differently.
/// </summary>
internal static partial class TriggeredIfWitness
{
    private const string Entries = "two or more nonland permanents entered the battlefield under your control this turn";

    private const string Greatest = "you control the artifact with the greatest mana value or tied for the greatest mana value";
    private const string NoTappedLands = "you control no tapped lands";
    private const string NoOtherCreatures = "you control no other creatures";
    private const string LandEntered = "you had a land enter the battlefield under your control this turn";
    private const string GainedLife = "you gained life this turn";
    private const string LostLife = "you lost life this turn";
    private const string GainedAndLostLife = "you gained and lost life this turn";
    private const string GainedOrLostLife = "you gained or lost life this turn";
    private const string OlderSource = "~ didn't enter the battlefield this turn";
    private const string SourcePresent = "~ is on the battlefield";
    private const string CreaturePresent = "this creature is on the battlefield";
    private const string NoGrowthCounter = "~ doesn't have a +1/+1 counter on it";
    private const string NoChargeCounters = "~ has no charge counters on it";

    /// <summary>"N or more" of a thing; <see cref="Things"/> lists each thing the words allow ("artifact or
    /// enchantment").</summary>
    private sealed record Count(int Needed, bool Another, IReadOnlyList<Thing> Things);

    private sealed record Thing(CardType Type, CardSubtype[] Subtypes, int Power = 1, bool Green = false, bool Blue = false,
        bool Token = false, bool Legendary = false, CounterType? Mark = null, bool ExplicitColorless = false,
        bool ArtifactCreature = false, bool Nontoken = false, bool Black = false, string? Name = null);

    internal const string Kicked = "it was kicked";
    internal const string CastWasKicked = "that spell was kicked";

    internal static bool IsKicked(string? condition) => condition == Kicked
        || condition == Kicked + " twice"
        || condition?.StartsWith(Kicked + " with its ", StringComparison.Ordinal) == true;

    internal static bool NeedsSourceOnBattlefield(string? condition) => condition is SourcePresent or CreaturePresent;

    public static bool Knows(string condition) =>
        NoManaSpentConditionGame.IsWording(condition) ||
        IsKicked(condition) || condition is CastWasKicked or EntrantNamesConditionGame.Text
            or JoinedConditionGame.Desert or OpponentLostLifeConditionGame.Text ||
        condition is "you're the monarch" or "you control your commander" or "you have max speed" or Entries or Greatest or NoTappedLands
        || NeedsSourceOnBattlefield(condition)
        || condition is GainedLife or LostLife or GainedAndLostLife or GainedOrLostLife or OlderSource or NoGrowthCounter or NoChargeCounters
            or DungeonTurnConditionGame.Death or TurnActionConditionGame.Cast
        || condition is HasInitiativeConditionGame.Words or CompletedDungeonConditionGame.Words or LandEntered or NoOtherCreatures
        || condition.StartsWith("~ has fewer than ", StringComparison.Ordinal) || TapStatus(condition) is not null
        || DeclaredAttackersAgainstYouConditionGame.Minimum(condition) > 0
        || TotalPower().IsMatch(condition) || Read(condition) is not null || PlayerCountConditionGame.Expect(condition) is not null
        || GraveyardCondition(condition) is not null || IsFact(condition);

    private const string MoreLands = "an opponent controls more lands than you";
    private const string Coven = "you control three or more creatures with different powers";

    [GeneratedRegex(@"^you(?:'ve)? gained (?<n>\d+) or more life this turn$")]
    private static partial Regex GainedAtLeast();

    [GeneratedRegex(@"^you control (?<n>a|two or more) tapped creatures?$")]
    private static partial Regex TappedCreatures();

    private static bool IsTurnFact(string condition) => GainedAtLeast().IsMatch(condition)
        || condition is DepartureConditionGame.UnderYourControl or DepartureConditionGame.YouControlled;

    /// <summary>A turn's fact, or a board's that no count of one kind of permanent says.</summary>
    internal static bool IsFact(string condition) =>
        IsTurnFact(condition) || condition is MoreLands or Coven || TappedCreatures().IsMatch(condition);

    private static int Lands(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.HasType(CardType.Land));

    private static void Make(TestGame game, Player you, string condition, bool met)
    {
        if (GainedAtLeast().Match(condition) is { Success: true } gained)
            you.GainLife(int.Parse(gained.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture) - (met ? 0 : 1));
        else if (TappedCreatures().Match(condition) is { Success: true } tapped)
        {
            var needed = tapped.Groups["n"].Value == "a" ? 1 : 2;
            for (var i = 0; i < needed; i++)
            {
                var creature = Fixture(you, new(CardType.Creature, []), 300 + i);
                Place(game, you, creature);
                // One too few tapped misses the words.
                if (met || i > 0) creature.Tap();
            }
        }
        else if (condition == MoreLands && met)
        {
            // The line games' board can have lands of yours: one opponent gets one more than that.
            var foe = game.Players.Last(player => player != you);
            for (var i = Lands(foe); i <= Lands(you); i++) Place(game, foe, Fixture(foe, new(CardType.Land, []), 400 + i));
        }
        else
        {
            TriggerConditionGame shared = condition switch
            {
                MoreLands => new MoreLandsConditionGame(),
                Coven => new DifferentPowersConditionGame(),
                _ => new DepartureConditionGame(),
            };
            shared.Set(game, you, condition, met);
        }
    }

    private static ConditionDef.GraveyardCount? GraveyardCondition(string text) =>
        text.Contains("graveyard", StringComparison.Ordinal)
            ? ConditionPhrases.Condition(text, card: null) as ConditionDef.GraveyardCount : null;

    [GeneratedRegex(@"^creatures you control have total power (?<n>\d+) or greater$")]
    private static partial Regex TotalPower();

    [GeneratedRegex(@"^you control (?<n>an?|another|two|three|four|five|six|seven|eight|nine|ten)(?: or more)? (?<what>.+)$")]
    private static partial Regex Controls();

    [GeneratedRegex(@"^~ has fewer than (?<n>two|three|four|five|six|seven|eight|nine|ten) (?<kind>charge|\+1/\+1) counters on it$")]
    private static partial Regex FewerCounters();

    private static readonly string[] Numbers =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    private static Count? Read(string condition)
    {
        if (Controls().Match(condition) is not { Success: true } match) return null;
        var n = match.Groups["n"].Value;
        var needed = n is "a" or "an" or "another" ? 1 : Array.IndexOf(Numbers, n);
        var what = match.Groups["what"].Value;
        if (Regex.Match(what, @"^creature with power (\d+) or greater$") is { Success: true } power)
            return new(needed, n == "another", [new(CardType.Creature, [],
                int.Parse(power.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))]);
        const string named = " named ";
        if (what.IndexOf(named, StringComparison.Ordinal) is > 0 and var at
            && ThingOf(what[..at]) is { } kind)
            return new(needed, n == "another", [kind with { Name = what[(at + named.Length)..] }]);
        var things = what.Split(" or ").Select(ThingOf).ToArray();
        return things.Any(thing => thing is null) ? null : new(needed, n == "another", things!);
    }

    private static Thing? ThingOf(string words)
    {
        const string legendary = "legendary ";
        const string nontoken = "nontoken ";
        if (words.StartsWith(legendary, StringComparison.Ordinal) && ThingOf(words[legendary.Length..]) is { } legend)
            return legend with { Legendary = true };
        if (words.StartsWith(nontoken, StringComparison.Ordinal) && ThingOf(words[nontoken.Length..]) is { Token: false } permanent)
            return permanent with { Nontoken = true };
        if (words.EndsWith(" planeswalker", StringComparison.Ordinal))
            return SubtypeOf(words[..^" planeswalker".Length]) is { } walker ? new(CardType.Planeswalker, [walker]) : null;
        return words switch
        {
            "artifact" or "artifacts" => new(CardType.Artifact, []),
            "enchantment" => new(CardType.Enchantment, []),
            "creature" or "creatures" => new(CardType.Creature, []),
            "colorless creature" => new(CardType.Creature, [], ExplicitColorless: true),
            "artifact creature" => new(CardType.Creature, [], ArtifactCreature: true),
            "creature with a counter on it" => new(CardType.Creature, [], Mark: CounterType.Charge),
            "creature with a +1/+1 counter on it" => new(CardType.Creature, [], Mark: CounterType.PlusOnePlusOne),
            "lands" => new(CardType.Land, []),
            "permanents" => new(CardType.Artifact, []),
            "token" or "tokens" => new(CardType.Artifact, [], Token: true),
            "green permanent" => new(CardType.Enchantment, [], Green: true),
            "black permanent" => new(CardType.Enchantment, [], Black: true),
            "blue permanent" => new(CardType.Enchantment, [], Blue: true),
            _ => SubtypeOf(words) is { } type ? new(TypeOf(type), [type]) : null,
        };
    }

    private static CardSubtype? SubtypeOf(string words)
    {
        var name = words == "Wolves" ? "Wolf" : words;
        return Enum.TryParse<CardSubtype>(name, out var type)
            || name.EndsWith('s') && Enum.TryParse(name[..^1], out type) ? type : null;
    }

    private static CardType TypeOf(CardSubtype subtype) => SubtypeClasses.PermanentType(subtype)
        ?? throw new NotSupportedException($"No permanent type for {subtype}.");

    /// <summary>Makes the words true for <paramref name="you"/> on the line games' board, which already has an artifact
    /// creature of every creature type, an enchantment, green creatures and power to spare. Only permanents that are no
    /// creature are added, so no line's "creatures you control" counts a new one.</summary>
    public static void Arrange(TestGame game, Player you, TriggeredWords words, Permanent? source = null)
    {
        var condition = words.If!;
        if (condition == CastWasKicked) return; // The cast game announces and pays for kicker.
        if (IsTurnFact(condition) && words.Trigger.Contains("attacks", StringComparison.Ordinal))
        {
            game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
            {
                Make(game, you, condition, met: true);
                return PriorityAction.Pass;
            });
            return;
        }
        if (IsFact(condition))
        {
            Make(game, you, condition, met: true);
            return;
        }

        // The attack's game runs a whole turn, which begins with no entries: they happen on the way to the attack.
        if (condition == Entries && words.Trigger.Contains("attacks", StringComparison.Ordinal))
        {
            game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
            {
                Enter(game, you, 2);
                return PriorityAction.Pass;
            });
            return;
        }

        if (PlayerCountConditionGame.Expect(condition) is { } expected)
            PlayerCountConditionGame.PutAtThreshold(game,
                expected.Who == ConditionDef.CountSubject.ThatPlayer ? game.Players.Last(p => p != you) : you, expected);
        else if (GraveyardCondition(condition) is { } graveyard)
            GraveyardCountArrangement.Enable(game, you, graveyard);
        else if (condition == OpponentLostLifeConditionGame.Text)
            new OpponentLostLifeConditionGame().Set(game, you, condition, met: true);
        else if (condition == DungeonTurnConditionGame.Death)
            new DungeonTurnConditionGame().Set(game, you, condition, met: true);
        else if (condition == TurnActionConditionGame.Cast)
            new TurnActionConditionGame().Set(game, you, condition, met: true);
        else if (condition is GainedLife or LostLife or GainedAndLostLife or GainedOrLostLife)
        {
            if (condition is GainedLife or GainedAndLostLife or GainedOrLostLife) you.GainLife(1);
            if (condition is LostLife or GainedAndLostLife) you.LoseLife(1);
        }
        else if (condition == JoinedConditionGame.Desert)
            game.Place(you, "Sunscorched Desert", ZoneType.Graveyard);
        else if (TapStatus(condition) is { } tapped)
        {
            if (tapped && !source!.IsTapped) source.Tap();
            if (!tapped && source!.IsTapped) source.Untap();
        }
        else if (condition == Entries) Enter(game, you, 2);
        else if (condition == "you're the monarch") Crown(game, you);
        else if (condition == "you control your commander") Commander(game, you, Fixture(you, new(CardType.Enchantment, []), 0));
        else if (condition == "you have max speed") you.Speed = 4;
        else if (condition == LandEntered) game.Enter(you, "Forest");
        else if (condition == NoOtherCreatures)
            foreach (var creature in you.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => card != source && card.IsEffectivelyCreature()).ToArray())
                game.Leave(creature, ZoneType.Exile);
        else if (condition == HasInitiativeConditionGame.Words) new HasInitiativeConditionGame().Set(game, you, condition, true);
        else if (condition == CompletedDungeonConditionGame.Words) new CompletedDungeonConditionGame().Set(game, you, condition, true);
        else if (condition == Greatest) Place(game, you, Artifact(you, 16));
        else if (condition == OlderSource) game.Services.TurnState.ClearEntryHistory();
        else if (Read(condition) is { } count && count.Things[0] is var first
            && (first.Type != CardType.Creature || first.Legendary || first.Mark is not null || first.ExplicitColorless || first.Name is not null))
            for (var i = 0; i < count.Needed; i++) Place(game, you, Fixture(you, count.Things[0], i));
    }

    /// <summary>The reading's condition is true of each board that just meets the words and false of each that just misses
    /// them, for a source that would count if "another" were not said.</summary>
    public static void Check(TriggeredAbilityDef frame, string condition)
    {
        if (condition == CastWasKicked)
        {
            // The cast game also plays the same spell with no kicker.
            Assert.IsType<ConditionDef.TriggeringSpellWasKicked>(frame.If);
            return;
        }
        if (condition == NoOtherCreatures)
        {
            Assert.Equal(ConditionPhrases.Condition(condition, card: null), frame.If);
            return;
        }
        if (NeedsSourceOnBattlefield(condition))
        {
            Assert.Equal(new ConditionDef.SourceInZone(ZoneType.Battlefield), frame.If);
            return;
        }
        if (condition == OlderSource)
        {
            var history = Assert.IsType<ConditionDef.SourceEnteredThisTurn>(frame.If);
            Assert.True(history.Negated);
            Assert.True(history.SpellsOutBattlefield);
            return;
        }
        var fewer = FewerCounters().Match(condition);
        if (condition is NoGrowthCounter or NoChargeCounters || fewer.Success)
        {
            var counters = Assert.IsType<ConditionDef.SelfHasFewerCounters>(frame.If);
            Assert.Equal(fewer.Success ? Array.IndexOf(Numbers, fewer.Groups["n"].Value) : 1, counters.Below);
            Assert.Equal(condition == NoChargeCounters || fewer.Groups["kind"].Value == "charge"
                ? CounterType.Charge : CounterType.PlusOnePlusOne, counters.Kind);
            return;
        }
        if (NoManaSpentConditionGame.IsWording(condition))
        {
            Assert.Equal(new ConditionDef.NoManaSpentOnTriggeringSpell(condition.EndsWith("that spell", StringComparison.Ordinal)), frame.If);
            return;
        }
        if (condition == OpponentLostLifeConditionGame.Text)
        {
            Assert.Equal(new ConditionDef.CountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.OpponentLifeLost), 1), frame.If);
            return;
        }
        if (condition is DungeonTurnConditionGame.Death or TurnActionConditionGame.Cast)
        {
            var fact = condition == DungeonTurnConditionGame.Death
                ? QuantityDef.TurnFact.CreatureDeaths : QuantityDef.TurnFact.NoncreatureSpellsCast;
            Assert.Equal(new ConditionDef.CountAtLeast(new QuantityDef.TurnCount(fact), 1), frame.If);
            return;
        }
        if (condition is GainedLife or LostLife or GainedAndLostLife or GainedOrLostLife)
        {
            var gained = new ConditionDef.CountAtLeast(new QuantityDef.LifeGainedThisTurn(), 1);
            var lost = new ConditionDef.CountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.YourLifeLost), 1);
            Assert.Equal<ConditionDef>(condition switch
            {
                GainedLife => gained,
                LostLife => lost,
                _ => new ConditionDef.Joined(gained, lost, Either: condition == GainedOrLostLife),
            }, frame.If);
            return;
        }
        if (condition == JoinedConditionGame.Desert)
        {
            Assert.Equal(ConditionPhrases.Condition(condition, card: null), frame.If);
            return;
        }
        if (GraveyardCondition(condition) is { } graveyard)
        {
            Assert.Equal(graveyard, frame.If);
            return;
        }
        if (PlayerCountConditionGame.Expect(condition) is { } expected)
        {
            Assert.Equal(expected, frame.If);
            return;
        }
        if (TapStatus(condition) is { } tapped)
        {
            Assert.Equal(tapped, Assert.IsType<ConditionDef.SourceTapState>(frame.If).Tapped);
            return;
        }
        if (DeclaredAttackersAgainstYouConditionGame.Minimum(condition) is > 0 and var minimum)
        {
            Assert.Equal(new ConditionDef.DeclaredAttackersAgainstYou(minimum), frame.If);
            return;
        }

        if (condition == EntrantNamesConditionGame.Text)
        {
            Assert.IsType<ConditionDef.EntrantHasNoNamesake>(frame.If);
            return;
        }

        if (condition == LandEntered)
        {
            Assert.IsType<ConditionDef.LandEnteredUnderYourControl>(frame.If);
            return;
        }
        if (condition == HasInitiativeConditionGame.Words)
        {
            Assert.IsType<ConditionDef.HasInitiative>(frame.If);
            return;
        }
        if (condition == CompletedDungeonConditionGame.Words)
        {
            Assert.IsType<ConditionDef.CompletedDungeon>(frame.If);
            return;
        }

        if (IsFact(condition))
        {
            foreach (var met in new[] { false, true })
            {
                using var game = new TestGame();
                var source = Fixture(game.Alice, new(CardType.Creature, [], 2), 100);
                Place(game, game.Alice, source);
                Make(game, game.Alice, condition, met);
                Assert.True(frame.If!.Holds(source, game.Alice) == met, $"'{condition}' is {(met ? "true" : "false")} here");
            }
            return;
        }

        var count = Read(condition);
        var total = TotalPower().Match(condition) is { Success: true } sum
            ? int.Parse(sum.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture) : (int?)null;
        foreach (var thing in count?.Things ?? [new Thing(CardType.Creature, [])])
        foreach (var met in new[] { false, true })
        {
            using var game = new TestGame();
            var you = game.Alice;
            // The source is one of the things only where the words say "another" or count more than one.
            var source = count is { Another: true }
                ? Fixture(you, thing, 100)
                : Fixture(you, new(CardType.Creature, [], total is null ? 1 : 2), 100);
            Place(game, you, source);
            if (total is { } power)
                Place(game, you, Fixture(you, new(CardType.Creature, [], power - (met ? 2 : 3)), 0));
            else if (condition == "you're the monarch") { if (met) Crown(game, you); }
            else if (condition == "you control your commander")
            {
                var commander = Fixture(you, new(CardType.Enchantment, []), 0);
                Commander(game, you, commander);
                if (!met) game.Leave(commander, Majik.Core.Zones.ZoneType.Command);
            }
            else if (condition == "you have max speed") you.Speed = met ? 4 : 3;
            else if (condition == Entries) Enter(game, you, met ? 2 : 1);
            else if (condition == NoTappedLands)
            {
                var land = (Permanent)game.Place(you, "Island");
                if (!met) land.Tap();
            }
            else if (condition == Greatest)
            {
                // A tie meets the words; one more mana value on the other side misses them.
                Place(game, you, Artifact(you, 3));
                Place(game, game.Bob, Artifact(game.Bob, met ? 3 : 4));
            }
            else
            {
                var counted = !count!.Another && (Is(source, thing) || condition.EndsWith(" more permanents", StringComparison.Ordinal)) ? 1 : 0;
                for (var i = counted; i < count.Needed - (met ? 0 : 1); i++) Place(game, you, Fixture(you, thing, i));
                // CR 111.6, 122.1. The wrong token status or counter kind misses an otherwise exact match.
                if (!met && thing.Name is { } exact)
                    Place(game, you, Fixture(you, thing with { Name = exact + " Witness" }, 200));
                if (!met && thing.Nontoken) Place(game, you, Fixture(you, thing with { Token = true }, 200));
                if (!met && thing.Mark == CounterType.PlusOnePlusOne)
                    Place(game, you, Fixture(you, thing with { Mark = CounterType.Charge }, 200));
                if (!met && thing.ArtifactCreature)
                {
                    Place(game, you, Fixture(you, thing with { Type = CardType.Artifact, ArtifactCreature = false }, 200));
                    Place(game, you, Fixture(you, thing with { ArtifactCreature = false }, 201));
                }
            }

            Assert.True(frame.If!.Holds(source, you) == met, $"'{condition}' is {(met ? "true" : "false")} here");
        }
    }

    private static bool? TapStatus(string condition) => condition switch
    {
        "~ is tapped" => true,
        "~ is untapped" => false,
        _ => null,
    };

    private static bool Is(Permanent source, Thing thing) =>
        thing is { Type: CardType.Creature, Subtypes.Length: 0, Legendary: false, Mark: null, ArtifactCreature: false }
        && (thing.Name is null || CardNames.Has(source, thing.Name))
        && source.GetEffectivePower() >= thing.Power;

    private static Permanent Fixture(Player you, Thing thing, int number)
    {
        var name = thing.Name ?? $"Fixture Thing {number}";
        var cost = thing.Green ? "{G}" : thing.Blue ? "{U}" : thing.Black ? "{B}" : "{1}";
        var builder = thing.Type switch
        {
            CardType.Creature => CardDefinition.Creature(name, cost, thing.Power, 8),
            CardType.Planeswalker => CardDefinition.Planeswalker(name, cost, 3),
            CardType.Artifact => CardDefinition.Artifact(name, cost),
            CardType.Land => CardDefinition.Land(name),
            _ => CardDefinition.Enchantment(name, cost),
        };
        if (thing.ArtifactCreature) builder.WithType(CardType.Artifact);
        if (thing.Subtypes.Length > 0) builder.WithSubtypes(thing.Subtypes);
        if (thing.Legendary) builder.WithSupertype(CardSupertype.Legendary);
        var card = (Permanent)DefinitionBuild.Build(builder.Build(), you);
        card.IsToken = thing.Token;
        if (thing.Mark is { } kind) card.Counters.Add(kind, 1);
        return card;
    }

    private static Permanent Artifact(Player you, int manaValue) =>
        (Permanent)DefinitionBuild.Build(CardDefinition.Artifact($"Fixture Relic {manaValue}", $"{{{manaValue}}}").Build(), you);

    private static void Place(TestGame game, Player you, Permanent card)
    {
        game.Place(you, (Card)card);
        if (!card.HasType(CardType.Planeswalker)) return;
        using (game.Game.EnterScope()) card.Counters.Add(CounterType.Loyalty, 3);
    }

    private static void Enter(TestGame game, Player you, int count)
    {
        for (var i = 0; i < count; i++) game.Enter(you, (Card)Fixture(you, new(CardType.Artifact, []), i));
    }

    private static void Crown(TestGame game, Player you)
    {
        using (game.Game.EnterScope()) Assert.True(game.Game.BecomeMonarch(you));
    }

    private static void Commander(TestGame game, Player you, Permanent commander)
    {
        game.Game.Commanders.Designate((Card)commander, you, cards: null);
        game.Place(you, (Card)commander);
    }
}
