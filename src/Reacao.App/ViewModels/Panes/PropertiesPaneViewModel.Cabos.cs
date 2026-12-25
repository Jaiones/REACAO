using Reacao.Core.Model;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Cabos de pós-tração da laje protendida pelo inspetor (TendonEdits): direção, espaçamento na laje inteira, cotas da
/// parábola (sobre os pilares e no meio do vão), força, área, perdas e grau. Os valores digitados ficam na tela até o
/// botão Lançar, que troca os cabos das lajes selecionadas e cria o caso, se faltar, num passo só de desfazer.
/// </summary>
public sealed partial class PropertiesPaneViewModel
{
    private sealed class TendonInput
    {
        public string Direction = "x";
        public double Spacing = 1.0, SupportCm = 6, SpanCm = 6, Force = 150, AreaCm2 = 1.0, Step = 1.0;
        public double Friction = 0.07, Wobble = 0.0007, SlipMm = 6, ElasticPct = 1, LongTermPct = 10;
        public PrestressLevel Level = PrestressLevel.Partial;
        public bool Bonded, BothEnds;
        public string Case = "Protensão";
    }

    private readonly TendonInput _tendon = new();

    private void AddTendonFields(IReadOnlyCollection<int> ids, IReadOnlyList<Plate> plates)
    {
        var t = _tendon;
        Fields.Add(new HeaderField(_l["tendon.header"]));
        var count = plates.Sum(p => p.Tendons?.Count ?? 0);
        Fields.Add(new ReadOnlyField(_l["tendon.count"], count == 0 ? _l["tendon.none"] : count.ToString(_l.Culture)));
        Fields.Add(new ChoiceField(_l["plate.slabDirection"],
            [new(_l["plate.slabDirection.x"], "x"), new(_l["plate.slabDirection.y"], "y"), new(_l["plate.slabDirection.both"], "xy")],
            t.Direction, v => t.Direction = (string)v));

        string Text(double v) => v.ToString("0.####", _l.Culture);
        void Value(string key, Func<double> get, Action<double> set, string unit, bool positive = true) =>
            Fields.Add(new TextField(_l[key], Text(get()), "", text =>
                Number(text, out var v) is { } error ? error : positive && !(v > 0) || v < 0 ? _l["properties.error.number"] : Set(() => set(v)), unit));
        static string? Set(Action a)
        {
            a();
            return null;
        }

        Value("tendon.spacing", () => t.Spacing, v => t.Spacing = v, "m");
        Value("tendon.supportEcc", () => t.SupportCm, v => t.SupportCm = v, "cm", positive: false);
        Value("tendon.spanEcc", () => t.SpanCm, v => t.SpanCm = v, "cm", positive: false);
        Value("tendon.step", () => t.Step, v => t.Step = v, "m");
        Value("tendon.force", () => t.Force, v => t.Force = v, "kN");
        Value("tendon.area", () => t.AreaCm2, v => t.AreaCm2 = v, "cm²");
        Value("tendon.friction", () => t.Friction, v => t.Friction = v, "1/rad", positive: false);
        Value("tendon.wobble", () => t.Wobble, v => t.Wobble = v, "1/m", positive: false);
        Value("tendon.slip", () => t.SlipMm, v => t.SlipMm = v, "mm", positive: false);
        Value("tendon.elastic", () => t.ElasticPct, v => t.ElasticPct = Math.Min(v, 100), "%", positive: false);
        Value("tendon.longTerm", () => t.LongTermPct, v => t.LongTermPct = Math.Min(v, 100), "%", positive: false);
        Fields.Add(new ChoiceField(_l["tendon.level"],
            Enum.GetValues<PrestressLevel>().Select(k => new Choice<object>(_l["tendon.level." + k], k)), t.Level, v => t.Level = (PrestressLevel)v));
        Fields.Add(new ChoiceField(_l["tendon.kind"], [new(_l["tendon.unbonded"], false), new(_l["tendon.bonded"], true)], t.Bonded, v => t.Bonded = (bool)v));
        Fields.Add(new ChoiceField(_l["tendon.ends"], [new(_l["tendon.oneEnd"], false), new(_l["tendon.bothEnds"], true)], t.BothEnds, v => t.BothEnds = (bool)v));
        Fields.Add(new TextField(_l["tendon.case"], t.Case, "", text => string.IsNullOrWhiteSpace(text) ? _l["properties.error.number"] : Set(() => t.Case = text.Trim())));
        Fields.Add(new ActionField(_l["tendon.lay"], _l["tendon.lay.hint"], _l["tendon.lay.action"], () => Message(LayTendons(ids))));
        if (count > 0)
            Fields.Add(new ActionField(_l["tendon.clear"], "", _l["tendon.clear.action"],
                () => Run(new EditCommand("edit.layTendons", d => ids.Aggregate(d, (x, id) => TendonEdits.Set(id, []).Apply(x)), ids.Count))));
    }

    private string? LayTendons(IReadOnlyCollection<int> ids)
    {
        var t = _tendon;
        var template = new SlabTendon("", [], [], t.Force, t.Case)
        {
            Area = t.AreaCm2 / 1e4, Friction = t.Friction, Wobble = t.Wobble, AnchorSlip = t.SlipMm / 1000, ElasticShortening = t.ElasticPct / 100,
            LongTermLosses = t.LongTermPct / 100, Bonded = t.Bonded, BothEnds = t.BothEnds, Prestressing = t.Level,
        };
        var lays = new Dictionary<int, IReadOnlyList<SlabTendon>>();
        try
        {
            foreach (var id in ids)
                lays[id] = TendonEdits.Lay(_document, id, t.Direction.Contains('x'), t.Direction.Contains('y'), t.Spacing, t.SupportCm / 100,
                    t.SpanCm / 100, t.Step, template);
        }
        catch (ArgumentException e)
        {
            return e.Message;
        }

        return Run(new EditCommand("edit.layTendons", d => lays.Aggregate(d, (x, l) => TendonEdits.Set(l.Key, l.Value).Apply(x)), lays.Values.Sum(l => l.Count)))
            ? null : _l["properties.error.number"];
    }
}
