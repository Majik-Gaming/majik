using System.Collections.Immutable;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(StaticDamageRedirectionFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class StandingRedirectionLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);
    public static bool Plays(CardEntity card, PrintedLine line) => NamedCardFactory.DeclaredDefinitionOf(card.Name)?
        .Faces.SelectMany(face => face.Abilities).Any(ability => ability is StaticDamageRedirectionDef) == true;
    public static TheoryData<string> Cards() => FamilyRegistry.LineFamily(StaticDamageRedirectionFamily.FamilyName).Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task RedirectsTheNamedDamage(string name) => Play(name);

    private static async Task Play(string name)
    {
        using var game = Table.New(deck: ["Plains", "Mountain"]);
        var permanent = (Permanent)game.Place(game.Alice, name);
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = FamilyRegistry.LineFamily(StaticDamageRedirectionFamily.FamilyName);
        var line = Assert.Single(PrintedLines.Of(card).Select(line => family.Read(card, line)).OfType<LineReading>());
        var frame = Assert.IsType<StaticDamageRedirectionDef>(Assert.Single(family.Define(line)!));
        var board = DamageRedirectSpellGame.ArrangeHits(game, [game.Alice], game.Bob, null, permanent, standing: frame);
        await board.Then();
        Assert.Equal(board.ExpectedResult(), board.Observe());
    }
}

internal sealed class DamageRedirectSpellGame : BoardSpellGame
{
    internal const string Id = "redirect-damage";
    internal override string Row => Id;
    internal override string Words => "all combat damage that would be dealt to you this turn is dealt to target attacking creature instead";
    internal override IEnumerable<string> OtherWords => ["prevent all combat damage that would be dealt to you this turn"];
    internal override bool SharesItsBoardWithMutants => true;

    internal static IEnumerable<string> Mutations(string words)
    {
        if (words.Contains("combat damage", StringComparison.Ordinal))
            yield return words.Replace("combat damage", "damage", StringComparison.Ordinal);
        if (words.Contains("another target", StringComparison.Ordinal))
            yield return words.Replace("another target", "target", StringComparison.Ordinal);
        if (words.Contains("would be dealt to you", StringComparison.Ordinal))
            yield return words.Replace("would be dealt to you", "would be dealt to an opponent", StringComparison.Ordinal);
        if (words.Contains("instead", StringComparison.Ordinal))
            yield return words[..words.LastIndexOf(" to ", StringComparison.Ordinal)] + " to you instead";
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        ArrangeHits(game, casters, foe, words);

    internal static Board ArrangeHits(TestGame game, IReadOnlyList<Player> casters, Player foe, string? words,
        Permanent? self = null, Func<bool>? resolved = null, StaticDamageRedirectionDef? standing = null)
    {
        using var scope = game.Game.EnterScope();
        var you = casters[0];
        var selfObject = self?.Ref;
        var grammar = Grammar.Engine.Start();
        var printed = self is null ? null : EmbeddedCardRepository.Shared.GetByName(self.Name) ?? new CardEntity { Name = self.Name };
        var (match, destination, next) = standing is not null ? (standing.Damage, standing.Destination, false)
            : DamageRedirectWords.Read(new Phrase(words!, printed, self is null ? Referent.None : Referent.Source), grammar)
                ?? throw new InvalidOperationException(words);
        var attacker = (Permanent)Put(game, foe, "Colossal Dreadmaw");
        var other = (Permanent)Put(game, foe, "Wall of Stone");
        var artifact = (Permanent)Put(game, foe, "Myr Enforcer");
        var ally = (Permanent)Put(game, you, "Rumbling Baloth");
        var host = (Permanent)Put(game, you, "Wall of Stone");
        var spells = grammar.Targets.Any(target => target.Description.Contains("target sorcery spell", StringComparison.Ordinal));
        if (spells) game.SetTurn(foe);
        var spell = spells || match.From.Kind == DamageEndpointKind.Spell
            ? CannotBeCounteredGames.Cast(game, foe, game.Place(foe, spells ? "Lava Spike" : "Shock", ZoneType.Hand), "R", you)
                .GetAwaiter().GetResult()
            : null;
        if (spells) game.SetTurn(you);
        LiveAttack.Declare(foe, you, attacker);
        LiveAttack.NoBlocks(foe);
        if (self is not null && (match.To.Kind == DamageEndpointKind.Attached || destination.Kind == DamageDestinationKind.Attached))
            self.AttachTo(match.To.Kind == DamageEndpointKind.Attached ? other : host);
        foreach (var seat in game.Players) seat.SetLifeTotal(50);

        var picked = new List<object>();
        var slots = new List<TargetSlot>();
        foreach (var spec in grammar.Targets)
        {
            var pool = TargetEvaluator.Candidates(spec, game.Context(you), new TargetChooser(you, self))
                .Where(candidate => spec.Rules.DistinctFromRequest is not { } earlier || candidate != picked[earlier]).ToArray();
            var target = new object?[] { spell, attacker, ally, host, foe, artifact }.First(
                option => option is not null && pool.Contains(option) && !picked.Contains(option))!;
            picked.Add(target);
            slots.Add(new([target], pool));
        }
        var chosenHosts = casters.Distinct().ToDictionary(caster => caster,
            caster => caster == you || destination.Kind != DamageDestinationKind.ChosenPermanent
                ? host : (Permanent)Put(game, caster, "Wall of Stone"));
        foreach (var caster in casters.Distinct())
            for (var i = 0; i < 2; i++)
                if (match.From.Kind == DamageEndpointKind.ChosenSource) game.Script(caster).QueueFromPile(attacker);
                else if (destination.Kind == DamageDestinationKind.ChosenPermanent) game.Script(caster).QueueFromPile(chosenHosts[caster]);

        var expected = new List<string>();
        var observed = new List<string>();
        var chosen = match.From.Kind == DamageEndpointKind.ChosenSource ? new DamageSourceChoice(attacker, attacker.Ref, false) : null;
        var witnesses = game.Players.Cast<object>().Concat(new object[] { ally, host, attacker, other, artifact })
            .Concat(chosenHosts.Values).Concat(self is null ? [] : [self]).Distinct().ToArray();
        var consumed = new HashSet<Player>();
        return new Board(() => string.Join(',', observed), "")
        {
            Slots = slots,
            ExpectedAfterPayment = () => string.Join(',', expected),
            Then = () =>
            {
                using var entered = game.Game.EnterScope();
                expected.Clear();
                observed.Clear();
                consumed.Clear();
                if (spell is not null)
                {
                    // PlayCard resolves the stack before the board observer runs.
                    observed.Add(Describe(game.Players.FirstOrDefault(seat => seat.LifeTotal < 50)));
                    expected.Add(Describe(resolved?.Invoke() != false ? foe : you));
                    return Task.CompletedTask;
                }
                foreach (var (dealer, recipient, combat) in Cases())
                {
                    if (DamageFunnel.IntentFor(recipient, 1, dealer, combat) is not { } hit) continue;
                    object? target = recipient;
                    foreach (var caster in casters.Reverse().Distinct())
                    {
                        var bindings = new DamageMatchBindings(caster, selfObject, self, Bind(match.From), Bind(match.To), chosen);
                        if (resolved?.Invoke() == false || consumed.Contains(caster) || standing is { OnlyUntapped: true } && self!.IsTapped
                            || !match.Matches(hit, bindings)) continue;
                        var named = destination.Find(hit, bindings, destination.Kind == DamageDestinationKind.ChosenPermanent ? chosenHosts[caster]
                            : destination.Kind == DamageDestinationKind.Target ? picked[destination.Slot] : null);
                        if (named is not (Permanent { IsPresentOnBattlefield: true } or Player { IsInGame: true })
                            || DamageFunnel.IntentFor(named, 1, dealer, combat) is not { } redirected) continue;
                        target = named;
                        hit = redirected;
                        if (next) consumed.Add(caster);
                    }
                    var actual = DamageFunnel.DealWithResult(recipient, 1, dealer, combat);
                    expected.Add($"1/{Describe(target)}");
                    observed.Add($"{actual.Amount}/{Describe(actual.Recipient)}");
                }
                return Task.CompletedTask;
            },
        };

        IEnumerable<(Permanent Source, object Recipient, bool Combat)> Cases()
        {
            yield return (other, foe, false);
            yield return (attacker, you, false);
            yield return (attacker, you, true);
            yield return (attacker, ally, true);
            yield return (attacker, foe, true);
            yield return (artifact, you, false);
            yield return (other, you, true);
            yield return (attacker, other, false);
            if (self is { IsPresentOnBattlefield: true } && self.IsEffectivelyCreature())
            {
                yield return (attacker, self, true);
                if (next) yield return (attacker, self, true);
                yield return (self, foe, true);
            }
            if (picked.Count > 0 && picked[0] is Permanent target && target != ally && target != self)
                yield return (attacker, target, false);
            if (standing is { OnlyUntapped: true })
            {
                self!.Tap();
                yield return (artifact, you, false);
                yield return (attacker, you, true);
            }
        }

        ImmutableHashSet<DamageObject>? Bind(DamageEndpoint endpoint) =>
            EffectDef.PreventAllDamageThisTurn.TakesSlot(endpoint)
                ? [EffectDef.PreventAllDamageThisTurn.DamageObjectOf(picked[endpoint.Slot])] : null;

        string Describe(object? target) => Array.IndexOf(witnesses, target).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
