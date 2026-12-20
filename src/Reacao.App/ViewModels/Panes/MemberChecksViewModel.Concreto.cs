using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Viga de concreto: números da trilha do ConcreteMemberDesigner, já formatados (vazios sem a verificação).</summary>
public sealed record ConcreteBeamRow(int Member, string Section, string Md, string As, string Vd, string AswS, string Tsd,
    double? Utilization, string Combination, string Status, MemberCheckRow Row);

/// <summary>Pilar de concreto: λ nas duas direções, esforços totais e a armadura da combinação que governa.</summary>
public sealed record ConcreteColumnRow(int Member, string Section, string Lambda, string Nd, string MdY, string MdZ, string As,
    double? Utilization, string Combination, string Status, MemberCheckRow Row);

/// <summary>Erro, aviso ou nota de uma barra na lista "Status dos elementos".</summary>
public sealed record ElementStatusRow(int Member, string Kind, string Code, string Message, MemberCheckRow Row);

// Tela do concreto em abas (referência de fluxo: Eberick; /mnt/project-files/concreto/fluxo-telas-concreto.md): Vigas,
// Pilares e Status dos elementos. Os números saem dos símbolos da trilha; escolher uma linha seleciona a barra.
public sealed partial class MemberChecksViewModel
{
    /// <summary>Tela do concreto: mostra as abas em vez da lista única.</summary>
    public bool IsConcrete { get; init; }

    public ObservableCollection<ConcreteBeamRow> BeamRows { get; } = [];

    public ObservableCollection<ConcreteColumnRow> ColumnRows { get; } = [];

    public ObservableCollection<ElementStatusRow> StatusRows { get; } = [];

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
                    F(row, k, "Md,tot,z"), F(row, k, "As"), row.Utilization, row.Combination, row.Status, row));
            }
            else
            {
                BeamRows.Add(new ConcreteBeamRow(row.Member, row.Section, F(row, "FLEXAO", "Md"), F(row, "FLEXAO", "As"),
                    F(row, "CORTANTE", "VSd"), F(row, "CORTANTE", "Asw/s"), F(row, "TORCAO", "TSd"), row.Utilization,
                    row.Combination, row.Status, row));
            }

            foreach (var n in row.Result.Notes)
                StatusRows.Add(new ElementStatusRow(row.Member, _l["concrete.status.kind." + n.Kind], n.Id, n.Message, row));
            foreach (var check in row.Result.Checks.Where(x => !x.Ok))
                StatusRows.Add(new ElementStatusRow(row.Member, _l["concrete.status.kind.Fails"], check.Id,
                    _l.Format("concrete.status.fails", check.Title, check.Utilization.ToString("0.00", c), check.Combination), row));
        }

        // Erros primeiro, depois "não atende", avisos e notas.
        var order = new[] { CriteriaIssueKind.Error.ToString(), "Fails", CriteriaIssueKind.Deviation.ToString(), CriteriaIssueKind.Note.ToString() }
            .Select(k => _l["concrete.status.kind." + k]).ToList();
        var sorted = StatusRows.OrderBy(s => order.IndexOf(s.Kind)).ThenBy(s => s.Member).ToList();
        StatusRows.Clear();
        foreach (var s in sorted)
            StatusRows.Add(s);
    }

    private static double? Sym(MemberCheckResult r, string check, string symbol) =>
        r.Checks.FirstOrDefault(x => x.Id == check)?.Trail.Symbols.FirstOrDefault(s => s.Name == symbol)?.Value;
}
