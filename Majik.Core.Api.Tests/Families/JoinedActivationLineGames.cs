using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(JoinedActivationFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class JoinedActivationLineGames
{
    private static readonly JoinedActivationFamily Reader = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces
        .SelectMany(face => face.Abilities).OfType<ActivatedAbilityDef>()
        .Any(ability => ((IAbilitySourceWriter)Reader).TryPrintAbility(ability) is not null) == true;

    public static bool Plays(CardEntity card, PrintedLine line) =>
        Reader.Read(card, line) is not null && (JoinedInstructionObservation.Read(Words(line.Text)) is not null
            || PermanentRiderObservation.Read(Words(line.Text)) is not null
            || JoinedTurnDamageGame.Read(Words(line.Text)) is not null
            || InstructionLifeResultGame.Reads(Words(line.Text))
            || GainControlInstructionGame.Reads(Words(line.Text))
            || DelayedCombatActivationGame.Reads(line.Text)
            || DelayedEndStepActivationGame.Read(Words(line.Text)) is not null
            || GraveyardReturnThenExileGame.Reads(Words(line.Text))
            || JoinedBoardLine.Read(Words(line.Text), card.Name) is not null
            || ReadAttachedExile(Words(line.Text)) is not null || NamesARole(Words(line.Text)));

    public static IPlaysLine LineGame { get; } = new CardLineGame(async (name, lines) =>
    {
        foreach (var line in lines) await Play(name, line.Reading);
    });

    public static TheoryData<string> Cards() => Reader.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryPrintedActivationResolvesInOrder(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var lines = PrintedLines.Of(card).Select(line => Reader.Read(card, line)).OfType<LineReading>().ToArray();
        Assert.NotEmpty(lines);
        foreach (var line in lines)
        {
            await Play(name, line);
            using var floor = Table.SeatAtLeast(4);
            await Play(name, line);
        }
    }

    private static string Words(string line)
    {
        var words = line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..];
        var timing = words.IndexOf(". Activate ", StringComparison.Ordinal);
        return timing < 0 ? words : words[..timing];
    }

    private static async Task Play(string name, LineReading reading)
    {
        var line = Reader.TryRender(reading)!;
        if (NamesARole(Words(line)))
        {
            await RoleAndIncubateInstructionInAGameTests.PlayActivation(name, Table.MinimumSeats);
            return;
        }
        if (GraveyardReturnThenExileGame.Reads(Words(line)))
        {
            await Play(name, reading, chooseGraveyardTarget: true);
            await Play(name, reading, chooseGraveyardTarget: false);
            await Play(name, reading, chooseGraveyardTarget: true, removeGraveyardTarget: true);
            return;
        }
        await Play(name, reading, chooseGraveyardTarget: null);
        // Activated in an end step, the permanent is still there when the change ends at cleanup (CR 514.2, 603.7).
        if (DelayedEndStepActivationGame.Read(Words(line)) is not null)
            await Play(name, reading, chooseGraveyardTarget: null, inTheEndStep: true);
    }

    private static async Task Play(string name, LineReading reading, bool? chooseGraveyardTarget, bool removeGraveyardTarget = false,
        bool inTheEndStep = false)
    {
        var line = Reader.TryRender(reading)!;
        var frame = Reader.From(reading);
        using var game = Table.New();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability => ability.Definition == frame);
        var resultWords = Words(line);
        if (InstructionLifeResultGame.Reads(resultWords)
            && frame?.Costs.OfType<CostDef.Sacrifice>().SingleOrDefault()?.Filter is
                ObjectFilter.And { B: ObjectFilter.HasName fodder })
        {
            await InstructionLifeResultGame.PlayNamedSacrifice(game, you, source, ability, fodder.Name, resultWords);
            return;
        }
        if (DelayedCombatActivationGame.Reads(line))
        {
            await DelayedCombatActivationGame.Play(game, you, source, line, ability);
            return;
        }
        if (DelayedEndStepActivationGame.Read(Words(line)) is { } departure)
        {
            await departure.Play(game, you, source, ability, line, nextTurn: inTheEndStep);
            return;
        }
        game.Services.Triggers.AddAbilitySuppression(source, trigger => ReferenceEquals(trigger.Source, source));
        var timing = line.IndexOf(". Activate ", StringComparison.Ordinal);
        var costOnly = line[..(line.IndexOf(": ", StringComparison.Ordinal) + 2)] + "You gain 1 life"
            + (timing < 0 ? "." : line[timing..]);
        var payment = new SimpleActivationGame(game, you, source, costOnly);
        game.SetTurn(you, turn: 2);
        payment.Arrange();
        if (InstructionLifeResultGame.Reads(resultWords))
        {
            var result = InstructionLifeResultGame.Watch(game, you, resultWords);
            Assert.True(await payment.ActivateAsync(ability));
            payment.CheckPaid();
            await game.ResolveAsync();
            result(1);
            return;
        }
        if (JoinedTurnDamageGame.Read(Words(line)) is { } prevention)
        {
            await prevention.Play(game, async target =>
            {
                var activated = await payment.ActivateAsync(ability, target);
                if (activated) payment.CheckPaid();
                return activated;
            });
            return;
        }
        if (chooseGraveyardTarget is { } choose)
        {
            await GraveyardReturnThenExileGame.Play(game, you, source, payment, ability, choose, removeGraveyardTarget);
            return;
        }
        if (ReadAttachedExile(Words(line)) is { } tokens)
        {
            await PlayAttachedExile(game, you, source, payment, ability, tokens);
            return;
        }
        if (JoinedBoardLine.Read(Words(line), name) is { } joined)
        {
            var scene = await joined.Arrange(game, you, () => source);
            Assert.True(await payment.ActivateAsync(ability, queueTargets: scene.Queue));
            payment.CheckPaid();
            await game.ResolveAsync();
            scene.Check();
            return;
        }
        var words = Words(line);
        if (GainControlInstructionGame.Reads(words))
        {
            var taken = GainControlInstructionGame.PutTarget(game, you, words);
            var observe = GainControlInstructionGame.Observe(game, you, source, words, taken);
            Assert.True(await payment.ActivateAsync(ability, taken));
            payment.CheckPaid();
            await game.ResolveAsync();
            observe(1);
            return;
        }
        var permanent = PermanentRiderObservation.Read(words);
        var printed = permanent is null ? Assert.IsType<JoinedInstructionObservation>(JoinedInstructionObservation.Read(Words(line))) : null;
        var foe = InstructionGame.Opponent(game, you);
        if (printed?.Discards == true)
        {
            DiscardInstructionGame.FillHands(game);
            foreach (var player in game.Players)
                for (var i = 0; i < 7; i++) game.Place(player, "Island", ZoneType.Library);
        }
        else if (printed?.TargetsPlayer == true) game.Place(foe, "Island", ZoneType.Library);
        object? target = permanent?.Aims == true
            ? game.Place(permanent.Opposing ? foe : you, permanent.Subject.Contains("enchantment creature", StringComparison.Ordinal)
                ? "Nyxborn Courser" : "Grizzly Bears")
            : printed?.TargetsPlayer == true || printed?.GraveyardTarget == "player" ? foe
            : printed?.GraveyardTarget is { } noun ? game.Place(foe, noun == "artifact" ? "Sol Ring" : "Grizzly Bears", ZoneType.Graveyard)
            : printed?.TargetsCreature == true ? game.Place(you, "Grizzly Bears")
            : printed?.TargetsLand == true ? game.Place(foe, "Mountain") : null;
        Assert.True(await payment.ActivateAsync(ability, target));
        payment.CheckPaid();
        if (target is not null)
            Assert.Contains(target, Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates);
        var recipient = target as Permanent ?? source;
        permanent?.Prepare(recipient);
        var watch = permanent?.Watch(recipient) ?? printed!.Watch(game, you, source, target);
        var ended = permanent?.WatchEnd(game, recipient);
        await game.ResolveAsync();
        watch();
        ended?.Invoke();
    }
    private static bool NamesARole(string words) => words.StartsWith("Draw a card. Create a ", StringComparison.Ordinal)
        && words.Contains(" Role token attached to ", StringComparison.Ordinal);

    private static string? ReadAttachedExile(string words) =>
        words.TrimEnd('.').Split(". ", 2, StringSplitOptions.None) is [var exile, var tokens]
            && AttachedHostObservations.Read(exile) is { Action: AttachedHostObservation.Exile }
            && (TokenWords.Of(tokens) is not null || PredefinedTokenWords.Read(tokens) is not null) ? tokens : null;

    private static async Task PlayAttachedExile(TestGame game, Player you, Permanent aura, SimpleActivationGame payment,
        ActivatedAbility ability, string tokens)
    {
        var host = (Permanent)game.Place(InstructionGame.Opponent(game, you), "Grizzly Bears");
        aura.AttachTo(host);
        var predefined = PredefinedTokenWords.Read(tokens)?.Watch(game, you);
        var creature = TokenWords.Of(tokens);
        Assert.True(await payment.ActivateAsync(ability));
        payment.CheckPaid();
        var watch = AttachedHostObservations.Watch(AttachedHostObservation.Exile, game, aura, host);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        var exile = Assert.Single(moves, move => move.Card == host && move.ToZone == ZoneType.Exile);
        var created = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(creature?.Count ?? PredefinedTokenWords.Read(tokens)!.Count, created.Length);
        foreach (var move in created)
        {
            Assert.True(moves.IndexOf(exile) < moves.IndexOf(move));
            Assert.Same(you, move.Card.Owner);
            creature?.Check((Permanent)move.Card, tokens);
        }
        watch(1, false);
        predefined?.Invoke(1);
    }

}
