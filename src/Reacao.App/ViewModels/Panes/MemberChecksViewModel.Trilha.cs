using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma verificação da barra escolhida, na lista com ✓ ou ✗.</summary>
public sealed record CheckItemRow(bool Ok, string Title, string Reference, string Utilization, MemberCheck Check)
{
    public string Mark => Ok ? "✓" : "✗";
}

/// <summary>Linha do "onde:": símbolo, significado, valor e unidade.</summary>
public sealed record WhereRow(string Symbol, string Meaning, string Value, string Unit);

/// <summary>Subpasso da verificação, recuado pela profundidade.</summary>
public sealed record StepRow(string Title, string Formula, string Value, string Mark, Avalonia.Thickness Indent);

/// <summary>Linha da tabela de dados da barra (seção, nós, comprimento, propriedades).</summary>
public sealed record SheetRow(string Label, string Value);

// Trilha no estilo de relatório (pedido do João, 20/12, referência de leitura: CYPE 3D): lista das verificações da barra com
// ✓/✗ e, na escolhida, critério, resultado, combinação e posição que governam, "onde:" com os valores e os passos.
public sealed partial class MemberChecksViewModel
{
    private StructuralModel? _model;
    private CheckSheet? _sheet;

    public ObservableCollection<CheckItemRow> CheckItems { get; } = [];

    public ObservableCollection<SheetRow> SheetHeader { get; } = [];

    public ObservableCollection<WhereRow> Where { get; } = [];

    public ObservableCollection<StepRow> Steps { get; } = [];

    [ObservableProperty]
    private CheckItemRow? _selectedCheck;

    /// <summary>Título da verificação escolhida, com o item da norma.</summary>
    [ObservableProperty]
    private string _checkTitle = "";

    /// <summary>Fórmula do critério.</summary>
    [ObservableProperty]
    private string _checkFormula = "";

    /// <summary>Resultado: η e se atende.</summary>
    [ObservableProperty]
    private string _checkResult = "";

    [ObservableProperty]
    private bool _checkOk;

    /// <summary>O critério com os números do "onde:" no lugar dos símbolos (vazio se algum símbolo não tem valor).</summary>
    [ObservableProperty]
    private string _checkNumbers = "";

    /// <summary>Combinação e posição que governam.</summary>
    [ObservableProperty]
    private string _checkContext = "";

    /// <summary>Resumo da lista: todas atendem ou quantas não.</summary>
    [ObservableProperty]
    private string _checksSummary = "";

    /// <summary>Notas da barra (hipóteses, recusas).</summary>
    [ObservableProperty]
    private string _memberNotes = "";

    public bool HasSheet => CheckItems.Count > 0 || MemberNotes.Length > 0;

    partial void OnSelectedCheckChanged(CheckItemRow? value) => FillCheck(value?.Check);

    /// <summary>Monta a lista e o cabeçalho da barra escolhida; abre na verificação que governa.</summary>
    private void FillSheet(MemberCheckRow? row)
    {
        CheckItems.Clear();
        SheetHeader.Clear();
        SelectedCheck = null;
        FillCheck(null);
        ChecksSummary = "";
        MemberNotes = "";
        if (row is null)
        {
            OnPropertyChanged(nameof(HasSheet));
            return;
        }

        var c = _l.Culture;
        _sheet = null;
        if (_model?.Members.Any(m => m.Id == row.Member) == true)
        {
            _sheet = IsConcrete ? Reacao.Codes.Concrete.ConcreteMemberDesigner.Sheet(_model, row.Result) : CheckSheet.Build(_model, row.Result);
            var h = _sheet.Header;
            SheetHeader.Add(new(_l["trail.sheet.member"], $"{h.Member} ({h.StartNode} → {h.EndNode})"));
            SheetHeader.Add(new(_l["trail.sheet.section"], h.Section));
            SheetHeader.Add(new(_l["trail.sheet.material"], h.Material));
            if (h.Code is { } code)
                SheetHeader.Add(new(_l["trail.sheet.code"], code));
            SheetHeader.Add(new(_l["trail.sheet.length"], $"{h.Length.ToString("0.###", c)} m"));
            SheetHeader.Add(new("A", $"{(h.Area * 1e4).ToString("0.##", c)} cm²"));
            SheetHeader.Add(new("I_y", $"{(h.InertiaY * 1e8).ToString("0.##", c)} cm⁴"));
            SheetHeader.Add(new("I_z", $"{(h.InertiaZ * 1e8).ToString("0.##", c)} cm⁴"));
            SheetHeader.Add(new("J", $"{(h.TorsionConstant * 1e8).ToString("0.##", c)} cm⁴"));
            // Flambagem: K·L nas duas direções sempre; L_b e C_b só no aço (o concreto não tem flambagem lateral).
            var steel = h.Code is { } k && !k.Contains("6118", StringComparison.Ordinal);
            foreach (var b in h.Buckling.Where(b => steel || b.Symbol.StartsWith('K')))
                SheetHeader.Add(new(b.Symbol, b.Value is { } v ? $"{Number(v, c)} {b.Unit}".TrimEnd() : _l["trail.sheet.auto"]));
            // f_ck, f_yk, CAA, c_nom e A_s,adot (só concreto; no aço vem vazio).
            foreach (var d in h.Details)
                SheetHeader.Add(new(d.Symbol, d.Text ?? (d.Value is { } v ? $"{Number(v, c)} {d.Unit}".TrimEnd() : "—")));
        }

        foreach (var check in row.Result.Checks)
            CheckItems.Add(new CheckItemRow(check.Ok, check.Title, check.Reference.ToString(), check.Utilization.ToString("0.000", c), check));
        var failing = row.Result.Checks.Count(x => !x.Ok);
        ChecksSummary = row.Result.Checks.Count == 0 ? _l["trail.sheet.none"]
            : failing == 0 ? _l["trail.sheet.allOk"] : _l.Format("trail.sheet.failing", failing);
        MemberNotes = string.Join("\n", row.Result.Notes.Select(n => $"• {n.Message}{(n.Reference is { } r ? $" ({r})" : "")}"));
        SelectedCheck = CheckItems.FirstOrDefault(i => i.Check == row.Result.Governing) ?? CheckItems.FirstOrDefault();
        OnPropertyChanged(nameof(HasSheet));
    }

    private void FillCheck(MemberCheck? check)
    {
        Where.Clear();
        Steps.Clear();
        if (check is null)
        {
            CheckTitle = CheckFormula = CheckNumbers = CheckResult = CheckContext = "";
            return;
        }

        var c = _l.Culture;
        var t = check.Trail;
        CheckTitle = $"{check.Title} ({check.Reference})";
        CheckFormula = t.Formula;
        CheckNumbers = "";
        CheckOk = check.Ok;
        CheckResult = _l.Format(check.Ok ? "trail.sheet.resultOk" : "trail.sheet.resultFails", check.Utilization.ToString("0.000", c));
        CheckContext = _l.Format("trail.sheet.context", check.Combination, check.X.ToString("0.###", c));
        if (_sheet?.Items.FirstOrDefault(i => i.Id == check.Id && i.Combination == check.Combination) is { } item)
        {
            CheckFormula = item.Criterion.Text;
            // Os esforços nos eixos locais abrem o "onde:"; na NBR 8800 M_y,Sd do critério é o eixo de menor inércia
            // (z local), então os locais não entram na conta com números.
            var values = new Dictionary<string, double>();
            foreach (var w in item.Where.SkipWhile(w => w.Symbol is "N_Sd" or "T_Sd" || LocalDemand.Contains(w.Symbol)))
                values.TryAdd(w.Symbol, w.Value);
            foreach (var w in item.Where.TakeWhile(w => w.Symbol is "N_Sd" or "T_Sd" || LocalDemand.Contains(w.Symbol)))
                if (!LocalDemand.Contains(w.Symbol))
                    values.TryAdd(w.Symbol, w.Value);
            // NBR 8800: x é o eixo de maior inércia (y local) e y o de menor (z local); o z local nulo não vem na lista.
            if (values.ContainsKey("M_x,Sd") && !values.ContainsKey("M_y,Sd"))
                values["M_y,Sd"] = item.Where.FirstOrDefault(w => w.Symbol == "M_z,Sd")?.Value ?? 0;
            CheckNumbers = Substitute(item.Criterion.Text, values, c) ?? "";
            foreach (var w in item.Where)
                Where.Add(new WhereRow(w.Symbol, w.Meaning, Number(w.Value, c), w.Unit));
            foreach (var st in item.Steps)
            {
                var value = double.IsNaN(st.Value) ? "" : $"{Number(st.Value, c)} {st.Unit}".TrimEnd();
                Steps.Add(new StepRow(st.Title, st.Formula.Text, value, "", new Avalonia.Thickness(16 * st.Depth, 0, 0, 0)));
            }

            return;
        }

        var seen = new HashSet<string>();
        foreach (var s in t.All().SelectMany(x => x.Symbols))
        {
            if (seen.Add(s.Name))
                Where.Add(new WhereRow(s.Name, s.Meaning, Number(s.Value, c), s.Unit));
        }

        foreach (var step in t.Steps)
            AddSteps(step, 0, c);
    }

    private void AddSteps(CalcStep step, int depth, CultureInfo c)
    {
        var value = double.IsNaN(step.Value) ? "" : $"{Number(step.Value, c)} {step.Unit}".TrimEnd();
        var mark = step.Verdict is { } v ? (v.Ok ? "✓" : "✗") : "";
        Steps.Add(new StepRow(step.Title, step.Formula, value, mark, new Avalonia.Thickness(16 * depth, 0, 0, 0)));
        foreach (var s in step.Steps)
            AddSteps(s, depth + 1, c);
    }

    private static readonly HashSet<string> LocalDemand = ["V_y,Sd", "V_z,Sd", "M_y,Sd", "M_z,Sd"];

    private static readonly System.Text.RegularExpressions.Regex Symbol =
        new(@"\p{L}[\p{L}0-9]*(?:_[\p{L}0-9]+(?:,[\p{L}0-9]+)*)?", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Troca cada símbolo da fórmula pelo módulo do valor (o critério compara intensidades: compressão entra positiva).
    /// Nulo quando algum símbolo não está em <paramref name="values"/>: melhor não mostrar a conta que mostrar meia conta.
    /// </summary>
    internal static string? Substitute(string formula, IReadOnlyDictionary<string, double> values, CultureInfo c)
    {
        var missing = false;
        var text = Symbol.Replace(formula, m =>
        {
            if (m.Value == "π")
                return m.Value;
            if (values.TryGetValue(m.Value, out var v) && !double.IsNaN(v))
                return Number(Math.Abs(v), c);
            missing = true;
            return m.Value;
        });
        return missing || text == formula ? null : text;
    }

    /// <summary>Número com casas conforme o tamanho: 1 234,5; 312,98; 0,0731; 1,2E-05.</summary>
    internal static string Number(double v, CultureInfo c) =>
        double.IsNaN(v) ? "—"
        : v == 0 ? "0"
        : Math.Abs(v) >= 1000 ? v.ToString("#,##0.#", c)
        : Math.Abs(v) >= 1 ? v.ToString("0.###", c)
        : Math.Abs(v) >= 1e-3 ? v.ToString("0.#####", c)
        : v.ToString("0.###E+0", c);
}
