using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// An activation that changes its source, one target or a group until cleanup (CR 602.2b, 611.2c, 514.2), played on a board
/// that holds something for every group, target and sacrifice the pool's lines name. Every permanent is compared before and
/// after, so a change that reaches one more or one fewer is seen.
/// </summary>
public sealed class PumpActivationProof : WholeLineProof<PumpActivationFamily>
{
    private const string Original = "original";
    private const string Fixture = "Pump fixture";

    public override string PartitionOf(LineReading node) => PumpActivationFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self ?? Fixture,
        TypeLine = "Artifact Enchantment Land Creature — Aura",
        // CR 607.2d: "the chosen creature" is read only on a card that chooses one.
        OracleText = Family.TryRender(node) is { } line && PartitionOf(node) == PumpActivationFamily.Chosen
            ? $"As this creature enters, choose another creature you control.\n{line}" : Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var printed = PumpActivationFamily.From((LineReading)scene.Facts[Original]!)!;
        var builder = SourceOf(Host((LineReading)scene.Facts[Original]!), printed);
        if (!omitLine) builder.WithAbility(PumpActivationFamily.From(node)!);
        // A source that chooses a creature as it enters meets the board first (CR 614.12).
        var chooses = TurnChangeRows.Of(printed.Effect)?.Who is Affected.Linked;
        Permanent? chosen = null;
        if (chooses)
        {
            builder.WithAbility(AffectedLinkedFamily.Setter);
            PumpBoard.Set(game, you, game.Bob);
            chosen = PumpBoard.ScriptChoice(game, you);
        }

        var built = (Permanent)DefinitionBuild.Build(builder.Build(), you);
        // Only a real move onto the battlefield asks an as-enters choice.
        var source = chooses ? game.Enter(you, built) : (Permanent)game.Place(you, built);
        // No fixed change to read off the definition: the amounts are read from the printed words.
        if (TurnChangeRows.Of(printed.Effect) is null)
        {
            var parameters = ((LineReading)scene.Facts[Original]!).Parameters;
            var held = source.Abilities.OfType<ActivatedAbility>().SingleOrDefault();
            held.Should().NotBeNull("the ability is installed");
            await PumpActivationProofTests.PlayAnnouncedX(game, you, game.Bob, source, held!, printed,
                parameters[(parameters.IndexOf(';') + 1)..]);
            return;
        }
        if (!chooses) PumpBoard.Set(game, you, game.Bob);

        var run = new PumpGame(game, you, source, printed, chosen);
        run.PreparePayment();
        if (source.Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } ability) await run.ActivateAsync(ability);
        scene.Facts["run"] = run;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        // An announced X is checked as it is played.
        if (scene.Facts.GetValueOrDefault("run") is PumpGame run) run.Check();
    }

    // The source is of every kind a line calls itself by, and big enough to live through any change of the pool.
    private static CardDefinitionBuilder SourceOf(CardEntity host, ActivatedAbilityDef frame)
    {
        var builder = CardDefinition.Creature(host.Name, "{1}", 3, 12);
        foreach (var (word, type) in new[] { ("this artifact", CardType.Artifact), ("this enchantment", CardType.Enchantment),
            ("this land", CardType.Land) })
            if (PumpGame.Line(frame).Contains(word, StringComparison.OrdinalIgnoreCase)) builder.WithType(type);
        return builder;
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var split = node.Parameters.IndexOf(';');
        var (partition, line) = (node.Parameters[..split], node.Parameters[(split + 1)..]);
        LineReading With(string changed) => node with { Parameters = $"{partition};{changed}" };

        yield return With("{1}, " + line);
        yield return With(line + " Activate only once each turn.");
        yield return With(line.Replace("until end of turn", "until your next turn", StringComparison.Ordinal));
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        var (cost, effect) = (line[..colon], line[colon..]);
        if (effect.Contains("+1/", StringComparison.Ordinal)) yield return With(cost + effect.Replace("+1/", "+4/", StringComparison.Ordinal));
        else if (effect.Contains("+2/", StringComparison.Ordinal)) yield return With(cost + effect.Replace("+2/", "+3/", StringComparison.Ordinal));
        if (effect.Contains("/+1", StringComparison.Ordinal)) yield return With(cost + effect.Replace("/+1", "/+4", StringComparison.Ordinal));
        else if (effect.Contains("/+0", StringComparison.Ordinal)) yield return With(cost + effect.Replace("/+0", "/+2", StringComparison.Ordinal));
        foreach (var (from, to) in new[] { (" flying", " vigilance"), (" indestructible", " reach"), (" menace", " trample"),
            (" trample", " menace"), (" deathtouch", " lifelink"), (" haste", " vigilance") })
            if (effect.EndsWith(from + " until end of turn.", StringComparison.Ordinal))
                yield return With(cost + effect.Replace(from, to, StringComparison.Ordinal));
        yield return node with { Parameters = $"{(partition == PumpActivationFamily.Self ? PumpActivationFamily.Group : PumpActivationFamily.Self)};{line}" };
    }
}

/// <summary>One activation of one printed frame: the board before, what the frame says will change, and the board after.</summary>
internal sealed class PumpGame(TestGame game, Player you, Permanent source, ActivatedAbilityDef frame, Permanent? entryChoice = null)
{
    private sealed record Seen(int Power, int Toughness, string Keywords, ZoneType Zone);

    private Dictionary<Permanent, Seen> _atStack = [];
    private Permanent[] _affected = [];
    private object[] _offered = [];
    private object[] _legal = [];
    private Permanent[] _untapped = [];
    private ActivatedAbility? _ability;
    private bool _sorcery;
    private int _uses;
    private int _expectedUses;

    internal static string Line(ActivatedAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    private TurnChange Change => TurnChangeRows.Of(frame.Effect)!;

    private IEnumerable<Permanent> Battlefield() =>
        game.Players.SelectMany(p => p.Zones.Battlefield.CardsView.OfType<Permanent>()).ToArray();

    private static Seen Look(Permanent permanent) => new(permanent.GetEffectivePower(), permanent.GetEffectiveToughness(),
        string.Join(' ', TurnChangeRows.Keywords.Where(k => CombatAbilities.HasKeyword(permanent, k))), permanent.Zone);

    // A second activation in the same turn, where the cost is mana alone and the line sets no limit (CR 602.5b).
    private int Allowed => frame.Timing.OnceEachTurn || frame.Timing.SorcerySpeed || frame.Costs.Any(c => c is not CostDef.Mana) ? 1 : 2;

    internal void PreparePayment()
    {
        source.ClearSummoningSickness();
        if (Line(frame).Contains("Sacrifice a suspected creature:", StringComparison.Ordinal))
        {
            var suspect = ActivationCostGame.Fodder(game, you, "suspected creature");
            game.Services.Effects.Register(AbilityEffects.LoseAll(suspect));
        }
        foreach (var cost in frame.Costs)
        {
            if (cost is CostDef.RemoveCounters removal)
                using (game.Game.EnterScope()) CountersService.Add(source, removal.Counter, removal.Count);
            if (cost is CostDef.Discard) game.Place(you, "Grizzly Bears", ZoneType.Hand);
        }
    }

    internal async Task ActivateAsync(ActivatedAbility ability)
    {
        OtherLines.SilenceSacrificeSiblings(game, this, source, frame.Costs);
        _ability = ability;
        _sorcery = ability.IsSorcerySpeed;
        _expectedUses = Allowed;
        // A sorcery-speed or own-turn activation waits for its controller's turn (CR 602.5d).
        if (frame.Timing.Window == ActivationWindow.YourUpkeepStep) game.SetTurn(you, StateMachine.StepStateType.Upkeep);
        else if (_sorcery || frame.Timing.Window == ActivationWindow.YourTurn) game.SetTurn(you);
        if (frame.Timing.If is { } condition && !condition.Holds(source, you))
            ConditionArrangement.Satisfy(game, you, source, condition.AsFilter());
        if (frame.Targets.Count > 0)
            _legal = [.. Battlefield().Where(p => (!frame.Targets[0].Rules.NotItsSource || p != source) && Picks(frame.Targets[0].Filter, p))];
        // Only mana the line prints is paid: a land or rock the board holds stays untapped.
        _untapped = [.. Battlefield().Where(p => p != source && !p.IsTapped)];
        var removals = frame.Costs.OfType<CostDef.RemoveCounters>().ToArray();
        var held = removals.Select(removal => source.Counters.Count(removal.Counter)).ToArray();
        for (var use = 0; use < _expectedUses; use++)
        {
            foreach (var cost in frame.Costs.OfType<CostDef.Mana>())
                ManaPayment.Add(game, you, ManaPayment.Pay(cost.Cost, 0, 0).Units);
            // The last legal object is a fixture creature, not the source and not what the cost takes first; one that
            // lives through the change is preferred, so that the amounts are seen.
            object[] chosen = _legal.Length == 0 ? []
                : [_legal.LastOrDefault(c => c != source && Lives((Permanent)c)) ?? _legal.LastOrDefault(c => c != source) ?? _legal[0]];
            if (frame.Costs.Any(c => c is CostDef.Sacrifice))
                game.Script(you).QueueFromBattlefield(candidates =>
                    candidates.FirstOrDefault(c => c != source && !chosen.Contains(c)) ?? candidates[0]);
            if (!await game.ActivateAsync(you, ability, chosen)) break;
            _uses++;
            if (use == 0 && frame.Targets.Count > 0)
                _offered = [.. game.Script(you).TargetRequestsSeen[^1].LegalCandidates];
        }

        // CR 118.3, 601.2h: the printed counters are gone before the ability resolves, and no more than those.
        for (var i = 0; i < removals.Length; i++)
            source.Counters.Count(removals[i].Counter).Should().Be(held[i] - _uses * removals[i].Count, Line(frame));
        game.Script(you).DiscardQueuedAnswers();
        _atStack = Battlefield().ToDictionary(p => p, Look);
        _affected = Affected();
        await game.ResolveAsync();
    }

    private bool Lives(Permanent permanent) => permanent.GetEffectiveToughness() + _expectedUses * Change.Toughness > 0;

    private bool Picks(Targeting.Selector filter, Permanent permanent) =>
        LiveDefinition.Picks(filter, new LiveScope(source, you, game.Services.Effects), permanent);

    // What the line says is changed, as the game stands while the ability is on the stack.
    private Permanent[] Affected()
    {
        if (Change.Who is Definitions.Affected.ThisObject) return source.Zone == ZoneType.Battlefield ? [source] : [];
        if (Change.Who is Definitions.Affected.Linked) return entryChoice is null ? [] : [entryChoice];
        if (Change.Who is Definitions.Affected.Each each) return [.. _atStack.Keys.Where(p => Picks(each.Filter, p))];
        return game.Services.Stack.Count == 0 ? [] : [.. ((ActivatedAbility)game.Services.Stack.Top!).ChosenTargets.SelectMany(t => t).OfType<Permanent>()];
    }

    internal void Check()
    {
        _expectedUses.Should().BePositive("the ability is installed");
        _uses.Should().Be(_expectedUses);
        _sorcery.Should().Be(frame.Timing.SorcerySpeed);
        you.ManaPool.Total.Should().Be(0);
        _untapped.Should().OnlyContain(p => !p.IsTapped, "nothing else pays");
        _ability!.IsUsedUpOnTurn(1).Should().Be(frame.Timing.OnceEachTurn);
        if (frame.Targets.Count > 0) _offered.Should().BeEquivalentTo(_legal);
        _affected.Should().NotBeEmpty("the board holds something for the line to change");

        var change = Change;
        foreach (var (permanent, before) in _atStack)
        {
            var times = _affected.Contains(permanent) ? _uses : 0;
            var creature = CurrentCharacteristics.HasType(permanent, CardType.Creature);
            if (times > 0 && creature && before.Toughness + times * change.Toughness <= 0)
            {
                permanent.Zone.Should().NotBe(ZoneType.Battlefield, "toughness 0 or less is checked after the whole effect (CR 704.5f)");
                continue;
            }

            var keywords = TurnChangeRows.Keywords.Where(k => before.Keywords.Split(' ').Contains(k.Split(' ')[0]) && HasBefore(before, k)
                || times > 0 && change.Keywords.Contains(k));
            var expected = new Seen(before.Power + times * change.Power, before.Toughness + times * change.Toughness,
                string.Join(' ', keywords), ZoneType.Battlefield);
            Look(permanent).Should().Be(expected, permanent.Name);
        }
    }

    // Keyword names hold spaces, so the joined list is read by whole names.
    private static bool HasBefore(Seen before, string keyword) => $" {before.Keywords} ".Contains($" {keyword} ", StringComparison.Ordinal);
}

/// <summary>Something for every group, target and sacrifice: a changeling of each colour, plain creatures of each
/// kind a line asks about, and a permanent of each other type.</summary>
internal static class PumpBoard
{
    private static readonly string[] Yours =
    [
        "Woodland Changeling", "Moonglove Changeling", "Mothdust Changeling", "Taurean Mauler", "Mirror Entity", "Universal Automaton",
        "Grizzly Bears", "Hill Giant", "Memnite", "Colossal Dreadmaw", "Wind Drake", "Boggart Brute", "Wall of Omens",
        "Jawbone Duelist", "Boreal Centaur", "Isamaru, Hound of Konda", "Gingerbrute", "Sol Ring", "Ghostly Prison", "Forest", "Swamp",
        "Desert",
    ];

    private static readonly string[] Theirs = ["Woodland Changeling", "Grizzly Bears", "Hill Giant", "Memnite", "Forest"];

    internal static void Set(TestGame game, Player you, Player foe)
    {
        var mine = Yours.Select(name => (Permanent)game.Place(you, name)).ToArray();
        foreach (var name in Theirs) game.Place(foe, name);
        using var scope = game.Game.EnterScope();
        CountersService.Add(mine[0], CounterType.PlusOnePlusOne, 1);
        CountersService.Add(mine[6], CounterType.PlusOnePlusOne, 1);
        TokenFactory.CreateCopies(mine[0], you, zones: game.Services.Zones);
    }

    /// <summary>The next entry choice of <paramref name="player"/> takes their Hill Giant, which is returned.</summary>
    internal static Permanent ScriptChoice(TestGame game, Player player)
    {
        var giant = player.Zones.Battlefield.CardsView.OfType<Permanent>().First(p => p.Name == "Hill Giant");
        game.Script(player).QueueChoice(_ => [giant]);
        return giant;
    }
}
