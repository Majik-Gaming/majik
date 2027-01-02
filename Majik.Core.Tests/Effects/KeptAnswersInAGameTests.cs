using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tests.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>A short way to a characteristic gives the answer of the complete layer pass (CR 613.1).</summary>
public sealed class KeptAnswersInAGameTests
{
    public static TheoryData<string, bool> Subjects()
    {
        var data = new TheoryData<string, bool>();
        foreach (var name in new[]
        {
            "Grizzly Bears", "Serra Angel", "Tarmogoyf", "Phyrexian Metamorph", "Mothdust Changeling", "Goblin King",
            "Smuggler's Copter", "Sol Ring", "Forest", "Graveyard Trespasser", "Dryad Arbor", "Delver of Secrets",
        })
        {
            data.Add(name, false);
            data.Add(name, true);
        }
        return data;
    }

    private static readonly (string Name, Action<TestGame, Permanent> Do)[] Changes =
    [
        ("nothing", static (_, _) => { }),
        ("+1/+1 counters", static (_, it) => it.Counters.Add(CounterType.PlusOnePlusOne, 2)),
        ("-1/-1 counter", static (_, it) => it.Counters.Add(CounterType.MinusOneMinusOne, 1)),
        ("-0/-1 counter", static (_, it) => it.Counters.Add(CounterType.MinusZeroMinusOne, 1)),
        ("flying counter", static (_, it) => it.Counters.Add(CounterType.Flying, 1)),
        ("bonus", static (game, it) => Register(game, PtEffects.PumpUntilEndOfTurn(it, 3, 1))),
        ("base size", static (game, it) => Register(game, PtEffects.BecomesPtUntilEndOfTurn(it, 7, 5))),
        ("switch", static (game, it) => Register(game, PtEffects.SwitchPt(it))),
        ("switch with counters", static (game, it) =>
        {
            it.Counters.Add(CounterType.PlusOnePlusOne, 1);
            it.Counters.Add(CounterType.MinusZeroMinusOne, 1);
            Register(game, PtEffects.SwitchPt(it));
        }),
        ("keyword", static (game, it) => Register(game, AbilityEffects.GrantUntilEndOfTurn(it, "Flying"))),
        ("loses all", static (game, it) => Register(game, AbilityEffects.LoseAll(it))),
        ("loses all with counter", static (game, it) =>
        {
            it.Counters.Add(CounterType.Flying, 1);
            Register(game, AbilityEffects.LoseAll(it));
        }),
        ("artifact too", static (game, it) => Register(game, TypeEffects.AddType(it, CardType.Artifact))),
        ("zombie too", static (game, it) => Register(game, TypeEffects.AddSubtype(it, CardSubtype.Zombie))),
        ("not a creature", static (game, it) => Register(game, TypeEffects.NotACreature(it))),
        ("animated", static (game, it) =>
        {
            Register(game, TypeEffects.Animation(it, [CardSubtype.Elemental], ["Haste"]));
            Register(game, PtEffects.AnimatedBasePt(it, 4, 4));
        }),
        ("face down", static (_, it) => it.MarkFaceDown()),
        ("turned", static (_, it) => { it.MdfcState?.Transform(); }),
        ("controlled", static (game, it) => it.ChangeController(game.Bob)),
        ("copied", static (game, it) => CopyEffects.RegisterCopy(game.Services.Effects, it,
            (Permanent)game.Place(game.Bob, "Serra Angel"))),
        ("group of several layers", static (game, it) => Register(game, Group(game, Selector.Permanents(ObjectFilter.Any),
            new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Zombie])),
            new LayerPart.Color(ColorChange.Set([ManaColor.Black])),
            new LayerPart.Abilities(AbilityChange.AddKeywords("Flying"))))),
        ("Blood Moon", static (game, _) => game.Enter(game.Bob, "Blood Moon")),
        ("Goblin King", static (game, _) => game.Enter(game.Bob, "Goblin King")),
        ("phased out", static (_, it) => Majik.Core.Game.PhaseGroups.Apply([it], [])),
        ("phased in again", static (_, it) => { Majik.Core.Game.PhaseGroups.Apply([it], []); Majik.Core.Game.PhaseGroups.Apply([], [it]); }),
    ];

    [Theory]
    [MemberData(nameof(Subjects))]
    public void EveryShortAnswerIsTheAnswerOfTheCompletePass(string name, bool token)
    {
        var wrong = new List<string>();
        foreach (var (change, apply) in Changes)
        {
            using var game = new TestGame();
            using var scope = game.Game.EnterScope();
            var it = (Permanent)game.Enter(game.Alice, name);
            if (token) it = TokenFactory.CreateCopies(it, game.Alice).Single();
            apply(game, it);

            var cold = Read(game, it, forget: true);
            var warm = Read(game, it, forget: false);
            var complete = Complete(game, it);
            if (cold != complete) wrong.Add($"{change}: cold {cold}\n  complete {complete}");
            if (warm != complete) wrong.Add($"{change}: warm {warm}\n  complete {complete}");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    private static string Complete(TestGame game, Permanent it)
    {
        // An effect on everything, in every layer that has a short way, that changes nothing.
        ContinuousEffect[] neutral =
        [
            Neutral(game, Layer.Type, ObjectFilter.Is(CardType.Battle), new LayerPart.Type(TypeChange.Add(types: [CardType.Artifact]))),
            Neutral(game, Layer.Abilities, ObjectFilter.Any, new LayerPart.Abilities(AbilityChange.RemoveKeyword("Nothing has this"))),
            Neutral(game, Layer.PT_Modify, ObjectFilter.Any, new LayerPart.PtModify(PtFormula.Of(0, 0))),
        ];
        foreach (var effect in neutral) game.Services.Effects.Register(effect);
        var answer = Read(game, it, forget: true);
        foreach (var effect in neutral) game.Services.Effects.Unregister(effect);
        return answer;
    }

    private static string Read(TestGame game, Permanent it, bool forget)
    {
        var layers = game.Services.Effects;
        var size = Ask(() => it is Creature creature ? layers.ComputePowerToughness(creature).ToString() : "-");
        var types = Ask(() => Words(layers.EffectiveTypes(it)));
        var subtypes = Ask(() => Words(layers.EffectiveSubtypes(it)));
        var supertypes = Ask(() => Words(layers.EffectiveSupertypes(it)));
        var keywords = Ask(() => Words(layers.EffectiveKeywords(it)));
        var colors = Ask(() => Words(layers.EffectiveColors(it)));
        var hasTypes = Ask(() => Words(Enum.GetValues<CardType>().Where(type => layers.ContainsType(it, type))));
        var hasSubtypes = Ask(() => Words(Enum.GetValues<CardSubtype>().Where(subtype => layers.ContainsSubtype(it, subtype))));
        var all = Ask(() => layers.Compute(it) is var full
            ? $"{Words(full.Types)}|{Words(full.Subtypes)}|{Words(full.Supertypes)}|{Words(full.Keywords)}|{Words(full.Colors)}|"
                + (full is CreatureCharacteristics body ? (body.Power, body.Toughness).ToString() : "-") : "");
        // Each membership question gives the line the set gives.
        Assert.Equal(types, hasTypes);
        Assert.Equal(subtypes, hasSubtypes);
        return $"{size} {types} / {subtypes} / {supertypes} / {keywords} / {colors} / {all}";

        string Ask(Func<string> read)
        {
            if (forget) layers.Invalidate();
            return read();
        }
    }

    private static string Words<T>(IEnumerable<T> values) =>
        string.Join(",", values.Select(static value => value!.ToString()!).Order(StringComparer.Ordinal));

    private static ContinuousEffect Neutral(TestGame game, Layer layer, ObjectFilter to, LayerPart part) =>
        new DefinedEffect(ContinuousEffectDef.Of(Selector.Permanents(to), part), layer, anchor: null, you: game.Alice);

    private static ContinuousEffect Group(TestGame game, Selector affects, params LayerPart[] parts)
    {
        var source = game.Place(game.Alice, new Artifact("Group Source", "{1}"));
        return new DefinedStaticEffect(ContinuousEffectDef.Of(affects, parts), Layer.Type, source);
    }

    private static void Register(TestGame game, ContinuousEffect effect) => game.Services.Effects.Register(effect);

    // ----- CR 614.12: the entrant as it would exist on the battlefield -----

    private const CharacteristicSet Line = CharacteristicSet.Types | CharacteristicSet.Subtypes | CharacteristicSet.Colors
        | CharacteristicSet.Abilities;

    private static readonly CharacteristicSet[] EntryReads =
    [
        CharacteristicSet.Types, CharacteristicSet.Subtypes, CharacteristicSet.Colors, CharacteristicSet.Abilities,
        CharacteristicSet.Power | CharacteristicSet.Toughness,
    ];

    /// <summary>Compares, each time the bus asks which replacements apply, the kept answer with one worked out now.</summary>
    private static (List<string> Wrong, Func<int> Asked) WatchEntries(TestGame game)
    {
        var wrong = new List<string>();
        var asked = 0;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) =>
            {
                if (move.ToZone != ZoneType.Battlefield || move.Card is not Permanent) return false;
                foreach (var reads in EntryReads)
                {
                    var kept = Row(LegacyBoard.EntryCharacteristics(move, reads));
                    string now;
                    using (game.Services.Effects.IsolateReadCaches()) now = Row(LegacyBoard.EntryCharacteristics(move, reads));
                    asked++;
                    if (kept != now) wrong.Add($"{move.Card.Name} {reads}: kept {kept}, now {now}");
                }
                return false;
            },
            static (move, _) => move));
        return (wrong, () => asked);
    }

    private static string Row(ObjectCharacteristics? row) => row is null ? "printed"
        : $"{Words(row.Types)}|{Words(row.Subtypes)}|{Words(row.Colors)}|{Words(row.Abilities.Select(a => a.Def.NameAsKeyword ?? ""))}"
            + $"|{row.Power}/{row.Toughness}";

    private static CardDefinition RiotForTheChosenColor() => CardDefinition.Creature("Chosen Color Fixture", "{2}", 2, 2)
        .WithAbility(AsEntersChoiceDef.OfColor())
        .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.OfChosenColor),
            new LayerPart.Abilities(AbilityChange.AddKeywords("Riot")))))
        .Build();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChoiceMadeAsThePermanentEntersIsReadByItsOwnStatic(bool ownColor)
    {
        using var game = new TestGame();
        var (wrong, asked) = WatchEntries(game);
        game.Services.Effects.Register(new DefinedEffect(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature)), new LayerPart.Color(ColorChange.Set([ManaColor.Red]))),
            Layer.Color, anchor: null, you: game.Alice));
        game.Script(game.Alice).QueueChoice(options =>
            [options.First(o => o.ToString() == (ownColor ? ManaColor.Red : ManaColor.Blue).ToString())]);
        game.Script(game.Alice).QueueYesNo(true);

        var entrant = (Permanent)DefinitionBuild.Build(RiotForTheChosenColor(), game.Alice);
        await game.EnterAsync(game.Alice, entrant);

        Assert.True(asked() > 0);
        Assert.Empty(wrong);
        Assert.Equal(ownColor ? ManaColor.Red : ManaColor.Blue, entrant.ChoicesMade?.Color);
        Assert.Equal(ownColor ? 1 : 0, entrant.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static readonly (string Name, Action<TestGame> Do)[] Boards =
    [
        ("empty", static _ => { }),
        ("Blood Moon", static game => game.Enter(game.Bob, "Blood Moon")),
        ("Blood Moon and a land static", static game =>
        {
            game.Enter(game.Bob, "Blood Moon");
            game.Enter(game.Alice, "Dryad of the Ilysian Grove");
        }),
        ("Dress Down", static game => game.Enter(game.Bob, "Dress Down")),
        ("Goblin King", static game => game.Enter(game.Alice, "Goblin King")),
        ("Kudo", static game => game.Enter(game.Alice, "Kudo, King Among Bears")),
        ("all Zombies", static game => Register(game, Group(game, Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Zombie]))))),
        ("Zombies are black and fly", static game =>
        {
            Register(game, Group(game, Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
                new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Zombie]))));
            Register(game, Group(game, Selector.Permanents(ObjectFilter.Is(CardSubtype.Zombie)),
                new LayerPart.Color(ColorChange.Set([ManaColor.Black]))));
            Register(game, Group(game, Selector.Permanents(ObjectFilter.Is(CardSubtype.Zombie)),
                new LayerPart.Abilities(AbilityChange.AddKeywords("Flying"))));
        }),
        ("Authority and Grumgully", static game =>
        {
            game.Enter(game.Bob, "Authority of the Consuls");
            game.Enter(game.Alice, "Grumgully, the Generous");
        }),
    ];

    [Theory]
    [InlineData("Grizzly Bears")]
    [InlineData("Goblin King")]
    [InlineData("Dryad Arbor")]
    [InlineData("Tarmogoyf")]
    [InlineData("Phyrexian Metamorph")]
    [InlineData("Sol Ring")]
    [InlineData("Graveyard Trespasser")]
    public async Task ATokenCopyEntersAsTheCompleteBoardWouldHaveIt(string name)
    {
        var wrong = new List<string>();
        foreach (var (board, build) in Boards)
        {
            using var game = new TestGame();
            build(game);
            var original = (Permanent)await game.EnterAsync(game.Alice, name);
            var (kept, asked) = WatchEntries(game);
            // The same board beside an effect that writes everything for nothing takes the whole-board pass.
            var projected = new List<string>();
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) =>
                {
                    if (move.ToZone != ZoneType.Battlefield || move.Card is not Permanent token) return false;
                    var shortWay = Keywords(LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Abilities));
                    using (game.Services.Effects.IsolateReadCaches())
                    {
                        var all = Neutral(game, Layer.Abilities, ObjectFilter.Is(CardType.Battle),
                            new LayerPart.Abilities(AbilityChange.AddKeywords("Flying")));
                        game.Services.Effects.Register(all);
                        var whole = Keywords(LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Abilities));
                        game.Services.Effects.Unregister(all);
                        if (shortWay != whole) projected.Add($"{token.Name}: short {shortWay}, whole {whole}");
                    }
                    return false;
                },
                static (move, _) => move));
            static string Keywords(ObjectCharacteristics? row) => // the reader asked for the abilities alone
                row is null ? "printed" : Words(row.Abilities.Select(a => a.Def.NameAsKeyword ?? "").Where(k => k.Length > 0));
            var tokens = TokenFactory.CreateCopies(original, game.Alice, 3);
            tokens = [.. tokens, .. TokenFactory.CreateCopies(tokens[0], game.Alice, 2, except: new CopyExceptions(AddTypes: [CardType.Artifact]))];
            if (asked() == 0) wrong.Add($"{board}: nothing asked");
            wrong.AddRange(kept.Select(w => $"{board}: {w}"));
            wrong.AddRange(projected.Select(w => $"{board}: {w}"));
            using var scope = game.Game.EnterScope();
            foreach (var token in tokens)
            {
                var read = Read(game, token, forget: false);
                var complete = Complete(game, token);
                if (read != complete) wrong.Add($"{board}: {read}\n  complete {complete}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // ----- the work of a short way -----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AskingAgainWalksNoEffects(bool token)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var it = (Creature)game.Enter(game.Alice, "Grizzly Bears");
        if (token) it = (Creature)TokenFactory.CreateCopies(it, game.Alice).Single();
        var other = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        // CR 611.2c. Each changes its own creature alone.
        for (var i = 0; i < 200; i++) Register(game, PtEffects.PumpUntilEndOfTurn(other, 1, 1));
        var layers = game.Services.Effects;
        Assert.Equal((2, 2), layers.ComputePowerToughness(it));
        layers.EffectiveTypes(it);
        layers.ContainsType(it, CardType.Creature);

        var walks = layers.EffectWalks;
        for (var i = 0; i < 50; i++)
        {
            Assert.Equal((2, 2), layers.ComputePowerToughness(it));
            Assert.Contains(CardType.Creature, layers.EffectiveTypes(it));
            Assert.True(layers.ContainsType(it, CardType.Creature));
            Assert.True(layers.ContainsSubtype(it, CardSubtype.Bear));
        }
        Assert.Equal(walks, layers.EffectWalks);

        // A change is read anew.
        it.Counters.Add(CounterType.PlusOnePlusOne, 1);
        Assert.True(layers.ContainsType(it, CardType.Creature));
        Assert.Equal((3, 3), layers.ComputePowerToughness(it));
        Assert.True(layers.EffectWalks > walks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PermanentsEnteringTogetherEachReadTheirOwnMove(bool reversed)
    {
        using var game = new TestGame();
        game.Enter(game.Alice, "Grumgully, the Generous");
        Register(game, Group(game, Selector.Permanents(ObjectFilter.Is(CardType.Artifact)),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature], subtypes: [CardSubtype.Zombie]))));
        var (wrong, asked) = WatchEntries(game);
        var cards = new[] { "Sol Ring", "Grizzly Bears", "Blood Moon", "Dryad Arbor" }
            .Select(name => (Permanent)game.Place(game.Alice, name, ZoneType.Hand)).ToList();
        if (reversed) cards.Reverse();

        await game.Services.Zones.MoveCardsToAsync([.. cards.Select(card => new Majik.Core.Services.ZoneMove(card, ZoneType.Battlefield))],
            Majik.Core.Abilities.ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null));

        Assert.True(asked() > 0);
        Assert.Empty(wrong);
        // CR 614.12. Only what was there before counts: the ring is a creature, and the land not yet a Mountain.
        foreach (var card in cards)
            Assert.Equal(card.Name == "Blood Moon" ? 0 : 1, card.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChangeOfTheBoardDuringTheEntryIsRead(bool token)
    {
        using var game = new TestGame();
        var (wrong, _) = WatchEntries(game);
        var bear = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        // Something writes the entrant's types and abilities before, so there is a kept answer to go stale.
        Register(game, Group(game, Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Enchantment])),
            new LayerPart.Abilities(AbilityChange.AddKeywords("Vigilance"))));
        // CR 616.1f. What applies is asked again after each replacement. This one leaves the move as it was.
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, history) => move.Card.Name == "Grizzly Bears" && history.Count == 0,
            (move, _) =>
            {
                Register(game, Group(game, Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
                    new LayerPart.Type(TypeChange.Add(types: [CardType.Artifact])),
                    new LayerPart.Abilities(AbilityChange.AddKeywords("Flying"))));
                return move;
            }));
        var seen = new List<bool>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) =>
            {
                if (move.Card.Name == "Grizzly Bears") seen.Add(move.EntersWithType(CardType.Artifact));
                return false;
            },
            static (move, _) => move));

        if (token) TokenFactory.CreateCopies(bear, game.Alice);
        else game.Enter(game.Alice, "Grizzly Bears");

        Assert.Empty(wrong);
        Assert.False(seen[0]);
        Assert.True(seen[^1]);
    }

    // ----- CR 613.6: one effect in several layers -----

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnEffectActsInEachOfItsLayersAloneAndInCompany(bool token, bool company)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var it = (Creature)game.Enter(game.Alice, "Grizzly Bears");
        if (token) it = (Creature)TokenFactory.CreateCopies(it, game.Alice).Single();
        it.Counters.Add(CounterType.PlusOnePlusOne, 1);
        Register(game, Group(game, Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Zombie])),
            new LayerPart.Color(ColorChange.Set([ManaColor.Black])),
            new LayerPart.Abilities(AbilityChange.AddKeywords("Flying")),
            new LayerPart.PtSet(PtFormula.Of(4, 5)),
            new LayerPart.PtModify(PtFormula.Of(1, 0))));
        if (company) Register(game, Neutral(game, Layer.PT_Modify, ObjectFilter.Any, new LayerPart.PtModify(PtFormula.Of(0, 0))));

        var full = game.Services.Effects.Compute(it);
        Assert.Contains(CardSubtype.Zombie, full.Subtypes.AsEnumerable());
        Assert.Equal([ManaColor.Black], full.Colors);
        Assert.Contains("Flying", full.Keywords.AsEnumerable());
        Assert.Equal((6, 6), game.Services.Effects.ComputePowerToughness(it));
    }

    // ----- CR 109.5, 613.1d: one count of what a player controls -----

    [Fact]
    public void ACountOfForestsFollowsEveryTypeChangeAndEachPlayer()
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var grows = CardDefinition.Creature("Forest Counter", "{2}", 1, 1)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents(!ObjectFilter.Other & ObjectFilter.YouControlAtLeast(2, ObjectFilter.Is(CardSubtype.Forest))),
                new LayerPart.PtModify(PtFormula.Of(2, 2))))).Build();
        var mine = (Creature)game.Enter(game.Alice, DefinitionBuild.Build(grows, game.Alice));
        var theirs = (Creature)game.Enter(game.Bob, DefinitionBuild.Build(grows, game.Bob));
        Check(1, 1);
        game.Enter(game.Alice, "Forest");
        var city = (Permanent)game.Enter(game.Alice, "Reliquary Tower");
        Check(1, 1);
        var dryad = (Permanent)game.Enter(game.Alice, "Dryad of the Ilysian Grove");
        Check(3, 1);
        game.Enter(game.Bob, "Forest");
        game.Enter(game.Bob, "Forest");
        Check(3, 3);
        game.Leave(dryad, ZoneType.Graveyard);
        Check(1, 3);
        var yavimaya = (Permanent)game.Enter(game.Bob, "Yavimaya, Cradle of Growth");
        Check(3, 3);
        game.Enter(game.Bob, "Blood Moon");
        // CR 613.8. Yavimaya is a Mountain and has no ability left.
        Check(1, 3);
        game.Leave(yavimaya, ZoneType.Graveyard);
        var spare = (Permanent)game.Enter(game.Alice, "Forest");
        Check(3, 3);
        Majik.Core.Game.PhaseGroups.Apply([spare], []);
        Check(1, 3);
        Majik.Core.Game.PhaseGroups.Apply([], [spare]);
        spare.ChangeController(game.Bob);
        Check(1, 3);
        mine.ChangeController(game.Bob);
        Check(3, 3);
        Assert.NotNull(city);

        void Check(int first, int second)
        {
            Assert.Equal(first, mine.GetEffectivePower());
            Assert.Equal(second, theirs.GetEffectivePower());
            using (game.Services.Effects.IsolateReadCaches())
            {
                Assert.Equal(first, mine.GetEffectivePower());
                Assert.Equal(second, theirs.GetEffectivePower());
            }
        }
    }

    // ----- CR 702.145, 702.179: the index never misses a keyword a permanent has -----

    private static readonly (string Name, RuleKeyword Keyword)[] RuleKeywordNames =
    [
        (DayboundNightbound.DayboundKeyword, RuleKeyword.Daybound),
        (DayboundNightbound.NightboundKeyword, RuleKeyword.Nightbound),
        (SpeedRules.Start, RuleKeyword.StartEngines),
    ];

    private static void TheIndexHasEveryKeyword(Majik.Core.Game.Game game, string when)
    {
        using var scope = game.EnterScope();
        foreach (var (name, keyword) in RuleKeywordNames)
        {
            var has = game.Players.SelectMany(player => player.Zones.Battlefield.GetCards()).OfType<Permanent>()
                .Where(permanent => permanent.IsPresentOnBattlefield && permanent.HasEffectiveKeyword(name)).ToList();
            if (has.Count > 0)
                Assert.True(game.Services.Effects.MayHaveRuleKeyword(game.Players, keyword), $"{when}: {has[0].Name} has {name}");
        }
    }

    private static readonly (string Name, Action<TestGame, Permanent> Do)[] KeywordChanges =
    [
        ("entered", static (_, _) => { }),
        ("turned", static (_, it) => it.MdfcState?.Transform()),
        ("phased out", static (_, it) => Majik.Core.Game.PhaseGroups.Apply([it], [])),
        ("phased in", static (_, it) =>
        {
            Majik.Core.Game.PhaseGroups.Apply([it], []);
            Majik.Core.Game.PhaseGroups.Apply([], [it]);
        }),
        ("controlled", static (game, it) => it.ChangeController(game.Bob)),
        ("copied token", static (game, it) =>
        {
            TokenFactory.CreateCopies(it, game.Bob);
            game.Leave(it, ZoneType.Graveyard);
        }),
        ("a copy of it", static (game, it) =>
        {
            CopyEffects.RegisterCopy(game.Services.Effects, (Permanent)game.Place(game.Bob, "Grizzly Bears"), it);
            game.Leave(it, ZoneType.Graveyard);
        }),
        ("keyword granted", static (game, it) => Register(game, AbilityEffects.GrantUntilEndOfTurn(
            (Permanent)game.Place(game.Bob, "Grizzly Bears"), DayboundNightbound.NightboundKeyword))),
        ("keyword added later", static (game, it) =>
        {
            var bear = (Permanent)game.Place(game.Bob, "Forest");
            bear.AddAbility(new Majik.Core.Abilities.KeywordAbility(SpeedRules.Start, bear, game.Bob));
        }),
        ("came back", static (game, it) =>
        {
            game.Leave(it, ZoneType.Exile);
            game.MoveOntoBattlefield(game.Alice, it);
        }),
    ];

    [Theory]
    [InlineData("Graveyard Trespasser")]
    [InlineData("Burnout Bashtronaut")]
    [InlineData("Aether Syphon")]
    [InlineData("Gas Guzzler")]
    [InlineData("Tireless Hauler")]
    public async Task NoRuleKeywordIsMissedHereOrInACopyOfTheGame(string name)
    {
        foreach (var (change, apply) in KeywordChanges)
        {
            using var game = new TestGame();
            var it = (Permanent)game.Enter(game.Alice, name);
            TheIndexHasEveryKeyword(game.Game, $"{change}, before");
            using (game.Game.EnterScope()) apply(game, it);
            TheIndexHasEveryKeyword(game.Game, change);
            await game.ResolveAsync(); // a copy of a game has no ability waiting for the stack
            TheIndexHasEveryKeyword(game.Game, $"{change}, resolved");
            using var copy = new GameCopy(game);
            TheIndexHasEveryKeyword(copy.Game, $"{change}, copy");
            using var nested = copy.Fork();
            TheIndexHasEveryKeyword(nested.Game, $"{change}, copy of the copy");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenCopyStartsDayAndSpeedByItself(bool inACopy)
    {
        using var game = new TestGame();
        var wolf = (Permanent)game.Place(game.Bob, "Graveyard Trespasser", ZoneType.Graveyard);
        var racer = (Permanent)game.Place(game.Bob, "Burnout Bashtronaut", ZoneType.Graveyard);
        if (!inACopy)
        {
            TokenFactory.CreateCopies(wolf, game.Alice);
            TokenFactory.CreateCopies(racer, game.Alice);
            await game.ResolveAsync();
            Assert.True(game.Game.DayNight.IsDay);
            // The Trespasser's own ability can raise the speed once more (CR 702.179d).
            Assert.InRange(game.Alice.Speed, 1, 2);
            Assert.Equal(0, game.Bob.Speed);
            return;
        }
        using var copy = new GameCopy(game);
        using (copy.Game.EnterScope())
        {
            TokenFactory.CreateCopies(copy.Of(wolf), copy.Of(game.Alice));
            TokenFactory.CreateCopies(copy.Of(racer), copy.Of(game.Alice));
        }
        await copy.ResolveAsync();
        Assert.True(copy.Game.DayNight.IsDay);
        Assert.InRange(copy.Of(game.Alice).Speed, 1, 2);
        Assert.Equal(0, copy.Of(game.Bob).Speed);
        Assert.True(game.Game.DayNight.IsNeither);
    }
}
