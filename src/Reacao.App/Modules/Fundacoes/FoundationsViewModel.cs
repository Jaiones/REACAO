using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>Esforços no topo da sapata numa combinação (kN e kN·m); de serviço vão ao solo, últimos ao concreto.</summary>
public sealed partial class FootingLoadRow(string name, string n, string ma, string mb, bool ultimate) : ObservableObject
{
    [ObservableProperty]
    private string _name = name;

    [ObservableProperty]
    private string _n = n;

    /// <summary>Momento no plano de a (gira em torno do eixo paralelo a b).</summary>
    [ObservableProperty]
    private string _ma = ma;

    [ObservableProperty]
    private string _mb = mb;

    [ObservableProperty]
    private bool _ultimate = ultimate;
}

/// <summary>Uma verificação da sapata numa combinação.</summary>
public sealed record FootingCheckRow(string Combination, string Item, string Value, string Limit, bool Ok);

/// <summary>
/// Módulo auxiliar de Fundações (ADR 0131, molde da ADR 0100), primeira parte: sapata isolada rígida com pilar centrado
/// num nó de apoio, com os esforços trazidos das reações do último resultado ou digitados, verificada pelas funções de
/// <see cref="SpreadFooting"/> (NBR 6118:2023, 22.6): tensão no solo nas combinações de serviço (com descolamento) e
/// tirantes e compressão diagonal junto ao pilar nas últimas. Nada vai para o arquivo: o modelo da fundação e o formato
/// ficam com o futuro Reacao.Foundations (ADR 0131, item 2).
/// </summary>
public sealed partial class FoundationsViewModel : ObservableObject
{
    private readonly Localizer _l;
    private readonly Func<ResultSet> _results;
    private ModelDocument _document = new();

    public FoundationsViewModel(Localizer l, Func<ResultSet>? results = null)
    {
        _l = l;
        _results = results ?? (() => ResultSet.Empty);
    }

    public ObservableCollection<FootingLoadRow> Loads { get; } = [];

    public ObservableCollection<FootingCheckRow> Checks { get; } = [];

    [ObservableProperty] private string _node = "";
    [ObservableProperty] private string _a = "2,0";
    [ObservableProperty] private string _b = "1,6";
    [ObservableProperty] private string _h = "0,6";
    [ObservableProperty] private string _ap = "0,4";
    [ObservableProperty] private string _bp = "0,2";
    [ObservableProperty] private string _cover = "0,05";
    [ObservableProperty] private string _fck = "25";
    [ObservableProperty] private string _soil = "300";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _error = "";

    /// <summary>Relê o documento; um só nó com apoio selecionado vira o nó da sapata.</summary>
    public void Refresh(ModelDocument d, SelectionSet selection)
    {
        _document = d;
        if (selection.Nodes.Count == 1 && d.Supports.ContainsKey(selection.Nodes.First()))
            Node = selection.Nodes.First().ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>As reações do nó em cada combinação do último resultado, no lugar das linhas de antes.</summary>
    [RelayCommand]
    private void FromModel()
    {
        Error = "";
        var set = _results();
        if (set.Model is null)
        {
            Error = _l["foundations.error.noResults"];
            return;
        }

        if (!int.TryParse(Node.Trim(), out var node) || set.Model.Supports.All(s => s.Node.Id != node))
        {
            Error = _l["foundations.error.node"];
            return;
        }

        var forces = new ResultDesignForces(set);
        if (forces.Combinations.Count == 0)
        {
            Error = _l["foundations.error.noCombinations"];
            return;
        }

        Loads.Clear();
        foreach (var c in forces.Combinations)
        {
            if (set.States.FirstOrDefault(s => s.Name == c.Name)?.State is not { } state)
                continue;
            var r = state.Reaction(node);
            // A reação para cima é a compressão na sapata; My gira no plano de a (x) e Mx no de b (y).
            Loads.Add(new FootingLoadRow(c.Name, Text(r.Fz), Text(r.My), Text(r.Mx), c.Ultimate));
        }
    }

    [RelayCommand]
    private void AddLoad() => Loads.Add(new FootingLoadRow(_l.Format("foundations.load.typed", Loads.Count + 1), "0", "0", "0", false));

    [RelayCommand]
    private void RemoveLoad(FootingLoadRow? row)
    {
        if (row is not null)
            Loads.Remove(row);
    }

    /// <summary>Verifica a sapata em cada linha de esforços.</summary>
    [RelayCommand]
    private void Check()
    {
        Error = "";
        Summary = "";
        Checks.Clear();
        if (!TryRead(out var g))
        {
            Error = _l["foundations.error.number"];
            return;
        }

        if (!(g.A > g.Ap && g.B > g.Bp && g.Ap > 0 && g.Bp > 0 && g.H > g.Cover && g.Cover > 0 && g.Fck >= 20 && g.Fck <= 90 && g.Soil > 0))
        {
            Error = _l["foundations.error.geometry"];
            return;
        }

        if (Loads.Count == 0)
        {
            Error = _l["foundations.error.noLoads"];
            return;
        }

        var d = g.H - g.Cover;
        var concrete = new ConcreteDesignParameters(g.Fck);
        var rigid = SpreadFooting.IsRigid(g.A, g.B, g.Ap, g.Bp, g.H);
        foreach (var row in Loads)
        {
            if (!(Parse(row.N) is { } n && Parse(row.Ma) is { } ma && Parse(row.Mb) is { } mb))
            {
                Error = _l.Format("foundations.error.load", row.Name);
                Checks.Clear();
                return;
            }

            if (n <= 0)
            {
                Add(row.Name, "foundations.check.tension", Text(n), "> 0", false);
                continue;
            }

            if (!row.Ultimate)
            {
                // Sapata toda comprimida pela distribuição plana; fora do núcleo, com descolamento.
                if (SpreadFooting.SoilPressure(n, ma, mb, g.A, g.B) is { } flat)
                    Add(row.Name, "foundations.check.soil", Text(flat.Max), Text(g.Soil), flat.Max <= g.Soil);
                else if (SpreadFooting.SoilPressureBiaxial(n, ma, mb, g.A, g.B) is { } lifted)
                {
                    Add(row.Name, "foundations.check.soil", Text(lifted.Max), Text(g.Soil), lifted.Max <= g.Soil);
                    Add(row.Name, "foundations.check.contact", lifted.ContactRatio.ToString("0%", _l.Culture), "—", true);
                }
                else
                    Add(row.Name, "foundations.check.outside", "—", "—", false);
                continue;
            }

            foreach (var (side, along, column) in new[] { ("a", g.A, g.Ap), ("b", g.B, g.Bp) })
            {
                if (SpreadFooting.Tie(n, along, column, d) is { } tie)
                    Add(row.Name, "foundations.check.tie." + side, $"{Text(tie)} kN · {(StrutAndTie.TieSteel(tie) * 1e4).ToString("0.00", _l.Culture)} cm²", "—", true);
                else
                    Add(row.Name, "foundations.check.strut." + side, "—", "tg θ ≥ 0,57", false);
            }

            var (tauSd, tauRd2) = SpreadFooting.ColumnFaceShear(n, g.A, g.B, g.Ap, g.Bp, d, concrete);
            Add(row.Name, "foundations.check.shear", Text(tauSd), Text(tauRd2), tauSd <= tauRd2);
        }

        var fails = Checks.Count(c => !c.Ok);
        Summary = (rigid ? "" : _l["foundations.flexible"] + " ")
            + (fails == 0 ? _l["foundations.ok"] : _l.Format("foundations.fail", fails));
    }

    private void Add(string combination, string key, string value, string limit, bool ok) =>
        Checks.Add(new FootingCheckRow(combination, _l[key], value, limit, ok));

    private string Text(double v) => v.ToString("0.0", _l.Culture);

    private static double? Parse(string s) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    private bool TryRead(out (double A, double B, double H, double Ap, double Bp, double Cover, double Fck, double Soil) g)
    {
        g = default;
        var values = new[] { A, B, H, Ap, Bp, Cover, Fck, Soil }.Select(Parse).ToList();
        if (values.Any(v => v is null))
            return false;
        g = (values[0]!.Value, values[1]!.Value, values[2]!.Value, values[3]!.Value, values[4]!.Value, values[5]!.Value, values[6]!.Value, values[7]!.Value);
        return true;
    }
}
