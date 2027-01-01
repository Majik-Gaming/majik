using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 702.24a–b. Price is one age counter's worth of costs; a mana alternative is
    /// chosen independently for each age. The full price is one resolution payment (CR 118.3).</summary>
    public sealed record CumulativeUpkeep : EffectDef
    {
        private static readonly SacrificeSource Unpaid = new(new Affected.ThisObject("it"));

        public CumulativeUpkeep(Seq<CostDef> price, CostDef.Mana? alternative = null)
        {
            if (price.Count == 0 || price.Any(part => part switch
                {
                    CostDef.Mana mana => !ManaCostFamily.IsFixedCost(mana.Cost),
                    CostDef.Life { Amount: > 0 } or CostDef.Discard { Group: null } or CostDef.Sacrifice { Group: null } => false,
                    _ => true,
                })
                || price.Count(part => part is CostDef.Sacrifice or CostDef.Discard) > 1)
                throw new ArgumentException("Unsupported cumulative upkeep price (CR 702.24a).", nameof(price));
            if (alternative is not null && (price is not [CostDef.Mana first] || first == alternative
                || !IsSingleColor(first.Cost) || !IsSingleColor(alternative.Cost)))
                throw new ArgumentException("Expected two distinct colored mana options (CR 702.24a).", nameof(alternative));
            Price = price;
            Alternative = alternative;
        }

        public Seq<CostDef> Price { get; }
        public CostDef.Mana? Alternative { get; }

        internal override string TriggerKeyword => CumulativeUpkeepFactory.Keyword;

        internal static bool IsSingleColor(string cost) =>
            cost is ['{', 'W' or 'U' or 'B' or 'R' or 'G', '}'];

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var parts = Price.Select(part => ActivationCostSource.Write(part, writer.CardName, writer.Namespaces)).ToArray();
            if (Array.Exists(parts, part => part is null)) return null;
            var or = Alternative is null ? "" : ", " + ActivationCostSource.Write(Alternative, writer.CardName, writer.Namespaces);
            return $"new EffectDef.CumulativeUpkeep(Seq.Of<CostDef>({string.Join(", ", parts)}){or})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var payer = context.Controller;
            if (context.CurrentSource is not { IsPresentOnBattlefield: true } source || payer.HasLost) return;

            await CountersService.AddAsync(new CounterAddIntent(source, CounterType.Age, 1)
            {
                PutBy = payer, ByEffect = true,
            }, resolution).ConfigureAwait(false);
            if (!resolution.SourceIsStillThatPermanent(source) || payer.HasLost) return;

            var ages = source.Counters.Count(CounterType.Age);
            ManaCost? mana = ManaCost.Zero;
            List<ICost>? other = null;
            if (Alternative is { } alternative && ages > 0)
            {
                var first = (CostDef.Mana)Price[0];
                mana = await ChooseMana(resolution, source, payer, ages, first, alternative).ConfigureAwait(false);
            }
            else if (ages > 0)
            {
                var binding = new CostContext(source, payer) { Resolving = true };
                foreach (var part in Price)
                {
                    if (part is CostDef.Mana printed)
                    {
                        mana = mana.Combine(RepeatMana(ManaCost.Parse(printed.Cost), ages));
                        continue;
                    }
                    (other ??= []).Add(RepeatPrice(part, ages).Bind(binding));
                }
            }

            if (payer.HasLost || !resolution.SourceIsStillThatPermanent(source)) return;
            if (mana is not null)
            {
                var arm = (IUnpaidArm)Unpaid;
                var offer = arm.OfferToAvoid(payer, mana, other, context)! with { Spend = ManaSpendContext.ForCumulativeUpkeep };
                if (await ResolutionPayment.PayWithReceiptAsync(offer, resolution).ConfigureAwait(false) is { Paid: true })
                    return;
            }
            if (!payer.HasLost) await Unpaid.Resolve(context).ConfigureAwait(false);
        }

        private static CostDef RepeatPrice(CostDef part, int ages) => part switch
        {
            CostDef.Life life => new CostDef.Life(checked(life.Amount * ages)),
            CostDef.Discard discard => new CostDef.Discard(checked(discard.Count * ages), discard.Filter),
            CostDef.Sacrifice sacrifice => new CostDef.Sacrifice(sacrifice.Filter, checked(sacrifice.Count * ages),
                ages == 1 ? sacrifice.Noun : RepeatedSacrificeNoun(sacrifice, ages)),
            _ => throw new InvalidOperationException("Unsupported cumulative upkeep cost."),
        };

        private static string RepeatedSacrificeNoun(CostDef.Sacrifice price, int ages) => price.Noun switch
        {
            "a land" => $"{ages} lands",
            "a creature" => $"{ages} creatures",
            _ => $"{price.Count * ages} permanents matching “{price.Noun}”",
        };

        private static ManaCost RepeatMana(ManaCost cost, int count)
        {
            if (cost.HybridPips.Count == 0 && cost.PhyrexianPips.Count == 0) return cost.TimesFixed(count);

            var total = ManaCost.Zero;
            // Build the independent mana requirements without concatenating printed generic symbols.
            while (count > 0)
            {
                if ((count & 1) != 0) total = total.Combine(cost);
                count >>= 1;
                if (count > 0) cost = cost.Combine(cost);
            }
            return total;
        }

        private static async ValueTask<ManaCost?> ChooseMana(ResolutionContext resolution, Permanent source, Player payer,
            int ages, CostDef.Mana first, CostDef.Mana second)
        {
            var spend = ManaSpendContext.ForCumulativeUpkeep;
            var colors = new[] { ManaCost.Parse(first.Cost), ManaCost.Parse(second.Cost) };
            ManaCost Total(int firstCount) => RepeatMana(colors[0], firstCount).Combine(RepeatMana(colors[1], ages - firstCount));

            // There are ages + 1 distinct totals for two single-color alternatives. Keep their
            // counts so the choices never search the 2^ages sequences or strand a later age.
            var decisions = resolution.DecisionsOf(payer);
            var firstChosen = 0;
            var secondChosen = 0;
            var viable = ReadViable();
            var low = 0;
            var high = viable.Count - 1;
            if (high < 0) return null;
            if (decisions is null) return Total(viable[0]);
            while (CanChooseBoth())
            {
                var label = $"{source.Name}: choose the cost for age counter {firstChosen + secondChosen + 1} of {ages}";
                var question = new ChooseOption(payer,
                    resolution.ForObject(new DecisionContext(DecisionReason.Modes, label)
                    {
                        Source = source, View = resolution.Game?.AsSeenBy(payer),
                    }, ChoiceOrigin.Cost), [first.Cost, second.Cost])
                {
                    RebuildAfterDeparture = original =>
                    {
                        viable = ReadViable();
                        low = 0;
                        high = viable.Count - 1;
                        return CanChooseBoth() ? original : null;
                    },
                };
                var chosen = await decisions.Ask(question, resolution.Ct).ConfigureAwait(false);
                if (chosen is not [var index]) break;
                if (index == 0)
                {
                    ++firstChosen;
                    if (viable[low] < firstChosen) ++low;
                }
                else
                {
                    ++secondChosen;
                    if (ages - viable[high] < secondChosen) --high;
                }
            }
            return low <= high ? Total(viable[low]) : null;

            bool CanChooseBoth() => low <= high && firstChosen < viable[high] && secondChosen < ages - viable[low];

            List<int> ReadViable()
            {
                var result = new List<int>();
                if (payer.HasLost || !resolution.SourceIsStillThatPermanent(source)) return result;
                var available = new ManaAvailability(PaymentContext.For(payer));
                for (var count = firstChosen; count <= ages - secondChosen; ++count)
                    if (available.CanProceed(available.CanPayWithAnySource(Total(count), spend, source)))
                        result.Add(count);
                return result;
            }
        }
    }
}
