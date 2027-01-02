using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The event side of a product row's games: it makes the event of a head happen, the near misses of the head
/// among them, and says how often the ability triggers. A new event row brings one of these and no instruction.</summary>
internal abstract class TriggerEventGame : ITriggeredPartition
{
    internal static IReadOnlyList<TriggerEventGame> All { get; } = TriggeredLinePartition.Discover<TriggerEventGame>();

    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>The words before the comma, each a shape the row holds.</summary>
    internal abstract IReadOnlyList<string> Heads { get; }

    internal virtual bool PlaysPrintedHead(string head) => Heads.Contains(head, StringComparer.Ordinal);

    /// <summary>The heads of an Aura's own event, played with the words that name its host only.</summary>
    internal virtual IReadOnlyList<string> HostedHeads => [];

    /// <summary>Why this event cannot play a specified instruction, independent of the runtime product.</summary>
    internal virtual string? Excludes(TriggerInstructionGame then, string head, string words) => null;

    /// <summary>Why an instruction cannot change its source after this event, if there is a reason.</summary>
    internal virtual string? CannotChangeSource => null;

    /// <summary>Whether an initial "it" in an instruction names the source of this event.</summary>
    internal virtual bool ItNamesSource => false;

    internal virtual bool ItNamesSourceFor(string head) => ItNamesSource;

    /// <summary>Whether the event names a player for an instruction that says "that player".</summary>
    internal virtual bool NamesPlayer(string head) => false;

    internal string? NoNamedPlayer(string head) =>
        NamesPlayer(head) ? null : "CR 603.2: the event does not name a player for this instruction.";

    /// <summary>Why a new copy would cause the event again, if this head can see its entry.</summary>
    internal virtual string? CopyEntersAgain(string head) => null;

    internal virtual string? NoCombatDamageAmount(string head) =>
        "CR 120.4b, 510.2: the instruction needs the amount of combat damage from a single hit.";

    internal virtual string? NoDamageAmount(string head) => NoCombatDamageAmount(head);

    /// <summary>Where the source is before the event: on the battlefield, or in its owner's hand for its own entry, which
    /// <see cref="Cause"/> then makes under "you".</summary>
    internal virtual ZoneType SourceStartsIn => ZoneType.Battlefield;

    internal virtual void Prepare(CardDefinitionBuilder fixture) { }

    /// <summary>Makes the events happen for the ability of <paramref name="you"/> on <paramref name="source"/> and resolves
    /// it. It calls <paramref name="watch"/> before the first instruction resolves, and what that returns once the last has,
    /// with how often the ability triggered: an event inside a turn looks before the turn's own changes and before
    /// "until end of turn" ends.</summary>
    internal abstract Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch);

    /// <summary>How many events an "or" head names, each played in a game of its own (<see cref="CauseHalf"/>).</summary>
    internal virtual int Halves => 1;

    internal virtual ZoneType StartsIn(int half) => SourceStartsIn;

    internal virtual Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        Cause(game, you, source, head, watch);

    /// <summary>The player whose objects the head speaks of: "you", or the last of your opponents.</summary>
    internal static Player Actor(TestGame game, Player you, string head) =>
        head.Contains("an opponent controls", StringComparison.Ordinal) ? game.Players.Last(seat => seat != you) : you;

    internal static Permanent Creature(TestGame game, Player owner, ZoneType zone = ZoneType.Battlefield) =>
        (Permanent)game.Place(owner,
            (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Grunt", "", 1, 4).Build(), owner), zone);
}

/// <summary>The instruction side: its words after the comma, and what one trigger must change. A new instruction row brings
/// one of these and no event.</summary>
internal abstract class TriggerInstructionGame : ITriggeredPartition
{
    internal static IReadOnlyList<TriggerInstructionGame> All { get; } = TriggeredLinePartition.Discover<TriggerInstructionGame>();

    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    internal abstract IReadOnlyList<string> Words { get; }

    /// <summary>Whether the words name the source's host, so they are played after <see cref="TriggerEventGame.HostedHeads"/>.</summary>
    internal virtual bool Hosted(string words) => false;

    internal virtual IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        Hosted(words) ? at.HostedHeads : at.Heads;

    /// <summary>Why these words cannot be played after this head, independent of the runtime product.</summary>
    internal virtual string? Excludes(TriggerEventGame at, string head, string words) => null;

    internal virtual bool IsControllerOnlyInstruction(string words) => false;

    internal virtual string? ExcludedByEvent(TriggerEventGame at, string head, string words) =>
        IsControllerOnlyInstruction(words) && at is (AttachedCombatDamageEventGame or AttachedDamageEventGame or EachStepEventGame or SelfCastEventGame
            or SelfAttackWithAnotherBearerEventGame or WatchedEntersOrAttacksEventGame or YourFirstMainPhaseEventGame)
                ? null : at.Excludes(this, head, words);

    /// <summary>Whether the words produce tokens counted by the damage from a single combat hit.</summary>
    internal virtual bool MakesDamageCountedTokens(string words) => false;

    internal virtual string GameFile => GetType().Name + ".cs";

    /// <summary>Puts out what the words act on and queues the choices, before the event happens: targets are chosen as the
    /// ability is put on the stack (CR 603.3d).</summary>
    internal virtual void Arrange(TestGame game, Player you, Permanent source, string head, string words) { }

    /// <summary>Arranges a pair when the fixture needs the event's referent as well as the instruction's words.</summary>
    internal virtual void ArrangeFor(TriggerEventGame at, TestGame game, Player you, Permanent source, string head, string words) =>
        Arrange(game, you, source, head, words);

    /// <summary>Queues the refusal of an instruction whose "you may" is its own choice and no yes or no (CR 603.5).</summary>
    internal virtual void Decline(TestGame game, Player you) { }

    /// <summary>The printed continuation still happens when the optional action is declined (CR 608.2c).</summary>
    internal virtual bool DecliningRunsFallback => false;

    /// <summary>Reads the board now; the returned check asserts that the instruction happened this many times since, and
    /// reached no other player.</summary>
    internal abstract Action<int> Watch(TestGame game, Player you, Permanent source, string words);

    /// <summary>Watches a pair whose expected result depends on the event's wording.</summary>
    internal virtual Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) => Watch(game, you, source, words);

    /// <summary>What the words still do after the event: a delayed ability is waited for here, outside the event, as
    /// the check of <see cref="Watch"/> may run while a player holds priority.</summary>
    internal virtual Task Finish(TestGame game, Player you) => Task.CompletedTask;

    protected static Player[] Opponents(TestGame game, Player you) => [.. game.Players.Where(seat => seat != you)];

    // CR 614.1a, 616.1. The replacement scenario places Doubling Season under the controller of the ability.
    protected static int TokenAndCounterMultiplier(Player player) =>
        1 << player.Zones.Battlefield.CardsView.Count(card => card.Name == "Doubling Season");

    protected static int Number(string words) => words.Contains(" two ", StringComparison.Ordinal) ? 2
        : words.Contains(" three ", StringComparison.Ordinal) ? 3 : 1;

    protected static int HitDamage(TestGame game, Permanent source)
    {
        var amount = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed).OfType<TriggeredAbility>()
            .Where(firing => firing.Source == source)
            .Sum(firing => firing.TriggeringAmount ?? throw new InvalidOperationException("The hit must supply an amount."));
        Assert.True(amount > 0);
        return amount;
    }

    // Every seat's life: the change is exactly the named one, seat by seat.
    protected static Action<int> Life(TestGame game, Func<Player, int> perTrigger)
    {
        var before = game.Players.Select(seat => (seat, seat.LifeTotal)).ToArray();
        return times =>
        {
            foreach (var (seat, life) in before) Assert.Equal(life + times * perTrigger(seat), seat.LifeTotal);
        };
    }
}

/// <summary>One event head and one instruction of the product, played in a real game (CR 603.2, 603.3).</summary>
internal static class TriggerProductGame
{
    internal const string May = "you may ";
    private const string SourceName = "Fixture Source";

    internal static IEnumerable<(TriggerEventGame Event, TriggerInstructionGame Instruction, string Head, string Words)>
        Candidates()
    {
        foreach (var at in TriggerEventGame.All)
        foreach (var then in TriggerInstructionGame.All)
        foreach (var words in then.Words)
        foreach (var head in then.HeadsFor(at, words))
            yield return (at, then, head, words);
        foreach (var (on, head, row, words) in ObjectAmountPairs)
            yield return (TriggerEventGame.All.Single(game => game.Id == on),
                TriggerInstructionGame.All.Single(game => game.Id == row), head, words);
    }

    // Additional printed variations of the shared rows. Keep these in the product's normal proof scenarios.
    internal static IReadOnlyList<(string Event, string Head, string Instruction, string Words)> ObjectAmountPairs { get; } =
    [
        ("attacks-alone", AttacksAloneEventGame.Head, "draw", "draw a card"),
        ("declared-attack-group", DeclaredGroupEventGame.Head, "draw", "draw a card"),
        ("declared-attack-group", DeclaredGroupEventGame.Head, "declared-attackers-change", DeclaredAttackersChangeInstructionGame.WordsInGame),
        ("entry", WatchedEntryEventGame.TokenBatch, "draw", "draw a card"),
        ("entry", WatchedEntryEventGame.AnotherDemon, "damage", "it deals damage equal to its power to any target"),
        ("self-entry", "When this creature enters", "joined", InstructionLifeResultGame.Vampires),
        ("self-death", "When this creature dies", "joined", InstructionLifeResultGame.Fixed(5)),
        ("your-step", "At the beginning of your upkeep", "joined", InstructionLifeResultGame.Fixed(1)),
        ("becomes-tapped", BecomesTappedEventGame.UntappedSelf, "joined", InstructionLifeResultGame.Fixed(1)),
        ("your-cast", "Whenever you cast a spell that targets this creature", "joined", InstructionLifeResultGame.Fixed(1)),
        ("self-attack", "Whenever this creature attacks", "turn-change-group",
            "each other Hero you control gets +X/+X until end of turn, where X is this creature's toughness"),
        ("self-attack", "Whenever this creature attacks", "turn-change-group",
            "you may have other attacking creatures get +X/+X until end of turn, where X is this creature's power"),
        ("self-attack", "Whenever this creature attacks", "turn-change-target",
            "another target legendary creature you control gets +X/+0 until end of turn, where X is this creature's power"),
        ("self-attack", "Whenever this creature attacks", "turn-change-target",
            "another target attacking creature gets +X/+X until end of turn, where X is this creature's power"),
        ("your-cast", "Whenever you cast a noncreature spell", "turn-change-target",
            "target creature gets +X/+0 until end of turn, where X is that spell's mana value"),
        ("your-cast", YourCastEventGame.TargetsOpposingCreature, "damage",
            "this creature deals damage equal to its power to up to one target creature"),
    ];

    internal static void PrepareObjectAmountSource(CardDefinitionBuilder card, string head, string words)
    {
        if (head == WatchedEntryEventGame.AnotherDemon) card.WithSubtype(CardSubtype.Demon);
        if (words.StartsWith("each other Hero ", StringComparison.Ordinal)) card.WithSubtype(CardSubtype.Hero);
        if (words.StartsWith("another target legendary ", StringComparison.Ordinal)) card.WithSupertype(CardSupertype.Legendary);
    }

    internal static TriggeredAbilityDef Frame(string head, string words)
    {
        var frame = TryFrame(head, words);
        Assert.True(frame is not null, $"the grammar does not read: {head}, {words}.");
        return frame!;
    }

    /// <summary>Null where the words are not read after this head: a departure reads only what the product holds.</summary>
    internal static TriggeredAbilityDef? TryFrame(string head, string words) => Grammar.Engine
        .ReadAbilitySyntax<TriggeredAbilityDef>(words.EndsWith('"') ? $"{head}, {words}" : $"{head}, {words}.",
            TriggeredLineFamily.Host(Self(head, words)), out _);

    private static string Self(string head, string words) => head.Contains("this Aura", StringComparison.Ordinal)
        || head == AttachedAttackEventGame.Enchanted && words.Contains("this Aura", StringComparison.Ordinal)
        || head is SelfBecomesTargetEventGame.Enchanted or SelfBecomesTargetEventGame.EnchantedSpell ? "this Aura"
        : head.Contains("this Equipment", StringComparison.Ordinal)
            || head == AttachedAttackEventGame.Equipped && words.Contains("this Equipment", StringComparison.Ordinal)
            ? "this Equipment" : "this creature";

    /// <summary>As <see cref="Allowed(TriggeredAbilityDef)"/>, by the words without "you may" where they read so: the grammar
    /// reads no optional line of a pair the product refuses, and an optional pair of one it allows must still read.</summary>
    internal static bool Allowed(string head, string words)
    {
        if (!words.StartsWith(May, StringComparison.Ordinal) || TryFrame(head, words[May.Length..]) is not { } bare)
            return TryFrame(head, words) is { } frame && Allowed(frame);
        // A token row plays the choice on some events only.
        var optional = bare with { Optional = true };
        return Allowed(bare) && (TriggerProduct.InstructionFor(bare) is not CreatureTokensRow then
            || then.MayBeOptionalIn(optional) || WatchedEventPartition.IsOptionalHitToken(optional));
    }

    /// <summary>Whether the product allows the pair: a head may lack what some of the words need.</summary>
    internal static bool Allowed(TriggeredAbilityDef frame) =>
        TriggerProduct.EventOf(frame.When) is { } on && TriggerProduct.InstructionFor(frame) is { } then
        && TriggerProduct.Allows(on, frame.When, then, frame.Effect, frame.Targets, frame.If);

    /// <summary>Plays the pair on a source of its own, so it proves the pair and no card: a card's printed line is played by
    /// <see cref="TriggeredPartitionGame.PlayCard"/>. <paramref name="owner"/> puts the source out and <paramref name="you"/> control it: the two
    /// differ for a control change (CR 108.3, 109.5).</summary>
    internal static async Task Play(TestGame game, Player owner, Player you, TriggerEventGame on, string head,
        TriggerInstructionGame then, string words, bool accepts = true, int half = 0, bool maxSpeed = false)
    {
        if (maxSpeed) Majik.Core.Keywords.SpeedRules.Change(you, 4);
        var frame = Frame(head, words);
        // An Aura's source is a fixture Aura the event game attaches as it enters.
        var card = (on is EnchantedPlayerAttackedEventGame
                ? CardDefinition.Enchantment(SourceName, "").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.Player))
                : Self(head, words) == "this Aura" || head.StartsWith("Whenever enchanted creature deals ", StringComparison.Ordinal)
                ? CardDefinition.Enchantment(SourceName, "").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
                : Self(head, words) == "this Equipment" || on is AttachedAttackEventGame or AttachedCombatDamageEventGame or AttachedDamageEventGame
                    ? CardDefinition.Artifact(SourceName, "").WithSubtype(CardSubtype.Equipment)
                    : CardDefinition.Creature(SourceName, "", 2, 8))
            .WithAbility(maxSpeed ? new MaxSpeedDef(frame) : frame);
        if (head == "When you control no other artifacts") card.WithType(Majik.Core.Cards.Types.CardType.Artifact);
        on.Prepare(card);
        PrepareObjectAmountSource(card, head, words);
        var source = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card.Build(), owner), on.StartsIn(half));
        if (owner != you && source.Zone == ZoneType.Battlefield) source.ChangeController(you);
        if (on is WatchedEntryEventGame) WatchedEntryEventGame.CheckOwnEntry(game, you, source, head);
        if (words.StartsWith(May, StringComparison.Ordinal))
            for (var i = 0; i < 16; i++) game.Script(you).QueueYesNo(accepts);
        var looked = 0;
        then.ArrangeFor(on, game, you, source, head, words);
        if (!accepts) then.Decline(game, you);

        await on.CauseHalf(half, game, you, source, head, () =>
        {
            var check = then.WatchFor(on, game, you, source, head, words);
            return times =>
            {
                Assert.True(times > 0);
                check(accepts || then.DecliningRunsFallback ? times : 0);
                looked++;
            };
        });

        Assert.Equal(1, looked);
        await then.Finish(game, you);
    }
}
