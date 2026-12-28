using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Codes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Viga de concreto: números da trilha do ConcreteMemberDesigner, já formatados (vazios sem a verificação).</summary>
public sealed record ConcreteBeamRow(int Member, string Section, string Md, string As, string Adopted, string Vd, string AswS, string Tsd,
    double? Utilization, string Combination, string Status, MemberCheckRow Row);

/// <summary>Pilar de concreto: λ nas duas direções, esforços totais e a armadura da combinação que governa.</summary>
public sealed record ConcreteColumnRow(int Member, string Section, string Lambda, string Nd, string MdY, string MdZ, string As,
    string Adopted, double? Utilization, string Combination, string Status, MemberCheckRow Row);

/// <summary>Erro, aviso ou nota de uma barra ("12") ou fundação ("F3") na lista "Status dos elementos"; fundação sem linha de barra.</summary>
public sealed record ElementStatusRow(string Member, string Kind, string Code, string Message, MemberCheckRow? Row);

// Tela do concreto em abas (referência de fluxo: Eberick; /mnt/project-files/concreto/fluxo-telas-concreto.md): Vigas,
// Pilares e Status dos elementos. Os números saem dos símbolos da trilha; escolher uma linha seleciona a barra.
public sealed partial class MemberChecksViewModel
{
    /// <summary>Tela do concreto: mostra as abas em vez da lista única.</summary>
    public bool IsConcrete { get; init; }

    public ObservableCollection<ConcreteBeamRow> BeamRows { get; } = [];

    public ObservableCollection<ConcreteColumnRow> ColumnRows { get; } = [];

    public ObservableCollection<ElementStatusRow> StatusRows { get; } = [];

    /// <summary>Bitola da armadura adotada: automática (a melhor de <see cref="BarChoice.Standard"/>) ou uma escolhida.</summary>
    public IReadOnlyList<Choice<double>> BarDiameters => _barDiameters ??=
        [new(_l["concrete.bar.auto"], 0), .. BarChoice.Standard.Select(d => new Choice<double>($"φ {(d * 1000).ToString("0.#", _l.Culture)}", d))];

    private IReadOnlyList<Choice<double>>? _barDiameters;

    [ObservableProperty]
    private Choice<double>? _beamBar;

    [ObservableProperty]
    private Choice<double>? _columnBar;

    partial void OnBeamBarChanged(Choice<double>? value) => Refill();

    partial void OnColumnBarChanged(Choice<double>? value) => Refill();

    private StructuralModel? _concreteModel;

    /// <summary>Fundações verificadas no último cálculo (FoundationChecks), para a lista de status.</summary>
    private IReadOnlyList<Reacao.Editor.Results.FoundationCheck> _foundations = [];
    private bool _filling;

    private void Refill()
    {
        if (_filling || _concreteModel is null || Rows.Count == 0)
            return;
        ClearConcrete();
        FillConcrete(_concreteModel);
    }

    [ObservableProperty]
    private ConcreteBeamRow? _selectedBeam;

    [ObservableProperty]
    private ConcreteColumnRow? _selectedColumn;

    [ObservableProperty]
    private ElementStatusRow? _selectedStatus;

    partial void OnSelectedBeamChanged(ConcreteBeamRow? value) => Selected = value?.Row ?? Selected;

    partial void OnSelectedColumnChanged(ConcreteColumnRow? value) => Selected = value?.Row ?? Selected;

    partial void OnSelectedStatusChanged(ElementStatusRow? value) => Selected = value?.Row ?? Selected;

    private void ClearConcrete()
    {
        BeamRows.Clear();
        ColumnRows.Clear();
        StatusRows.Clear();
    }

    /// <summary>Distribui as linhas pelas abas: pilar pelo papel da barra, o resto é viga.</summary>
    private void FillConcrete(StructuralModel model)
    {
        if (!IsConcrete)
            return;
        _concreteModel = model;
        _filling = true;
        BeamBar ??= BarDiameters[0];
        ColumnBar ??= BarDiameters[0];
        _filling = false;

        var c = _l.Culture;
        string F(MemberCheckRow row, string check, string symbol, string format = "0.##") =>
            Sym(row.Result, check, symbol) is { } v && double.IsFinite(v) ? v.ToString(format, c) : "";

        foreach (var row in Rows)
        {
            var member = model.Members.First(m => m.Id == row.Member);
            if (model.EffectiveDesign(member).Role == MemberRole.Column)
            {
                const string k = "FLEXO_COMPRESSAO";
                var lambda = "";
                if (Sym(row.Result, k, "b") is { } b && Sym(row.Result, k, "h") is { } h)
                {
                    // λ da trilha quando o designer grava; senão ℓe·√12/lado (em torno de y o lado é h, em torno de z é b).
                    var ly = Sym(row.Result, k, "λy") ?? Math.Sqrt(12) * Sym(row.Result, k, "ℓe,y")!.Value / h;
                    var lz = Sym(row.Result, k, "λz") ?? Math.Sqrt(12) * Sym(row.Result, k, "ℓe,z")!.Value / b;
                    lambda = $"{ly.ToString("0", c)} / {lz.ToString("0", c)}";
                }

                ColumnRows.Add(new ConcreteColumnRow(row.Member, row.Section, lambda, F(row, k, "Nd"), F(row, k, "Md,tot,y"),
                    F(row, k, "Md,tot,z"), F(row, k, "As"), ColumnBars(row.Result.Checks.FirstOrDefault(x => x.Id == k), Sym(row.Result, k, "As")), row.Utilization, row.Combination,
                    row.Status, row));
            }
            else
            {
                BeamRows.Add(new ConcreteBeamRow(row.Member, row.Section, F(row, "FLEXAO", "Md"), F(row, "FLEXAO", "As"),
                    BeamBars(model, member, Sym(row.Result, "FLEXAO", "As"), Sym(row.Result, "FLEXAO", "b"),
                        row.Result.Checks.FirstOrDefault(c => c.Id == "FLEXAO")?.Forces is { My: < 0 }), F(row, "CORTANTE", "VSd"), F(row, "CORTANTE", "Asw/s"), F(row, "TORCAO", "TSd"), row.Utilization,
                    row.Combination, row.Status, row));
            }

            foreach (var n in row.Result.Notes)
                StatusRows.Add(new ElementStatusRow(row.Member.ToString(c), _l["concrete.status.kind." + n.Kind], n.Id, n.Message, row));
            foreach (var check in row.Result.Checks.Where(x => !x.Ok))
                StatusRows.Add(new ElementStatusRow(row.Member.ToString(c), _l["concrete.status.kind.Fails"], check.Id,
                    _l.Format("concrete.status.fails", check.Title, check.Utilization.ToString("0.00", c), check.Combination), row));
        }

        // Fundações gravadas: notas (peso próprio, pilar tracionando) e verificações que não atendem.
        foreach (var f in _foundations)
        {
            var id = "F" + f.Foundation.Id.ToString(c);
            foreach (var n in f.Result.Notes)
                StatusRows.Add(new ElementStatusRow(id, _l["concrete.status.kind." + n.Kind], n.Id, n.Message, null));
            foreach (var check in f.Result.Checks.Where(x => !x.Ok))
                StatusRows.Add(new ElementStatusRow(id, _l["concrete.status.kind.Fails"], check.Id,
                    _l.Format("concrete.status.fails", check.Title, check.Utilization.ToString("0.00", c), check.Combination), null));
        }

        foreach (var row in _slabStatus)
            StatusRows.Add(row);

        // Erros primeiro, depois "não atende", avisos e notas.
        var order = new[] { CriteriaIssueKind.Error.ToString(), "Fails", CriteriaIssueKind.Deviation.ToString(), CriteriaIssueKind.Note.ToString() }
            .Select(k => _l["concrete.status.kind." + k]).ToList();
        var sorted = StatusRows.OrderBy(s => order.IndexOf(s.Kind)).ThenBy(s => s.Member).ToList();
        StatusRows.Clear();
        foreach (var s in sorted)
            StatusRows.Add(s);
    }

    // O resumo da tela conta barras: diz à parte quantas linhas de laje, punção e fundação pedem atenção.
    private string OtherElements()
    {
        var note = _l["concrete.status.kind.Note"];
        var count = StatusRows.Count(s => s.Row is null && s.Kind != note);
        return count > 0 ? " " + _l.Format("concrete.status.other", count) : "";
    }

    /// <summary>Barras da viga para a As da trilha (cm²) na largura b, pelo <see cref="BarChoice"/>.</summary>
    private string BeamBars(StructuralModel model, Member member, double? asCm2, double? width, bool top)
    {
        if (asCm2 is not { } a || !double.IsFinite(a) || width is not { } b)
            return "";
        try
        {
            var criteria = ConcreteCriteria.For(model, member);
            var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
            var bars = BarChoice.ForArea(a * 1e-4, b, cover, criteria.StirrupDiameter, criteria.Aggregate, BeamBar?.Value is > 0 and var d ? [d] : criteria.BarDiameters, criteria.MaxLayers, criteria.BeamFewestBars, top ? criteria.VibratorGap : 0);
            return Bars(bars.Count, bars.Diameter, bars.Area, bars.Layers);
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            return "—";
        }
    }

    /// <summary>Barras do detalhamento do pilar; com a bitola escolhida na tela, a mesma quantidade nessa bitola.</summary>
    private string ColumnBars(MemberCheck? check, double? asCm2)
    {
        if (asCm2 is not { } a || !double.IsFinite(a))
            return "";
        var area = a * 1e-4;
        if (check is null || ConcreteMemberDesigner.ColumnBars(check) is not { } bars)
            return "—";
        if (ColumnBar?.Value is > 0 and var chosen)
            bars = bars with { Diameter = chosen };
        return Bars(bars.Count, bars.Diameter, bars.Area, 1) + (bars.Area < area - 1e-12 ? " ✗" : "");
    }

    private string Bars(int count, double diameter, double area, int layers)
    {
        var c = _l.Culture;
        var text = $"{count} φ {(diameter * 1000).ToString("0.#", c)} ({(area * 1e4).ToString("0.##", c)} cm²)";
        return layers > 1 ? _l.Format("concrete.bar.layers", text, layers) : text;
    }

    private static double? Sym(MemberCheckResult r, string check, string symbol) =>
        r.Checks.FirstOrDefault(x => x.Id == check)?.Trail.Symbols.FirstOrDefault(s => s.Name == symbol)?.Value;
}
