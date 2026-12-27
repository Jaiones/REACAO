using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>
/// Ajuste automático das sapatas isoladas gravadas que não atendem (FoundationChecks.Resize, da frente Concreto): a tela
/// mostra as dimensões antes e depois e só grava, num passo de desfazer, quando o usuário aplica.
/// </summary>
public sealed partial class FoundationsViewModel
{
    private IReadOnlyList<FootingResize> _resizes = [];

    /// <summary>Uma linha por sapata ajustada: número, dimensões antes → depois e se passou a atender.</summary>
    public ObservableCollection<FootingResizeRow> Resizes { get; } = [];

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ApplyResizeCommand))] private bool _canApplyResize;

    [RelayCommand]
    private void Resize()
    {
        Error = "";
        Resizes.Clear();
        _resizes = [];
        CanApplyResize = false;
        var set = _results();
        if (set.Model is null)
        {
            Error = _l["foundations.error.noResults"];
            return;
        }

        // As fundações do documento como estão agora; as reações, do último cálculo.
        _resizes = FoundationChecks.Resize(ModelBridge.ToModel(_document), set);
        string Size(Foundation f) => $"{Num(f.A)} × {Num(f.B)} × {Num(f.H)} m";
        // Só a armadura muda: a linha diz as barras, senão parecia "2,35 → 2,35" sem mudança nenhuma.
        string Bars(Foundation f) => string.Join(", ", (f.Bars ?? []).Select(x => $"{x.Position}: {x.Count} φ {Num(x.Diameter * 1000)}"));
        foreach (var r in _resizes)
            Resizes.Add(new FootingResizeRow((Size(r.Before) == Size(r.After) && Bars(r.Before) != Bars(r.After)
                ? _l.Format("foundations.resize.bars", r.Before.Id, Size(r.Before), Bars(r.Before), Bars(r.After))
                : _l.Format("foundations.resize.row", r.Before.Id, Size(r.Before), Size(r.After)))
                + (r.After.Cover == r.Before.Cover ? "" : _l.Format("foundations.resize.cover", Num(r.Before.Cover * 100), Num(r.After.Cover * 100))), r.Ok));
        if (_resizes.Count == 0)
            Error = _l["foundations.resize.none"];
        CanApplyResize = _run is not null && _resizes.Any(r => r.Changed);
    }

    /// <summary>
    /// Uma sapata isolada em cada apoio que ainda não tem fundação, com fck, cobrimento, σ_adm e atrito dos campos: o pilar
    /// pela seção da barra que chega ao nó, malha inicial de φ 12,5 c/ 15 e o ajuste automático até atender. Um passo de
    /// desfazer. Teste do galpão 10 × 20 m (25/12): eram dez sapatas digitadas uma a uma.
    /// </summary>
    [RelayCommand]
    private void GenerateFootings()
    {
        Error = "";
        Resizes.Clear();
        var set = _results();
        if (_run is null)
            return;
        if (set.Model is null)
        {
            Error = _l["foundations.error.noResults"];
            return;
        }

        var taken = _document.Foundations.SelectMany(f => f.Columns.Select(c => c.Node)).ToHashSet();
        var id = FoundationEdits.NextId(_document);
        if (StartFootings(_document.Supports.Keys.Where(n => !taken.Contains(n)).Order().Select(n => (id++, n, ColumnAt(n) ?? (0.2, 0.2)))) is not { } made)
        {
            Error = _l["foundations.error.number"];
            return;
        }

        if (made.Count == 0)
        {
            Error = _l["foundations.generate.none"];
            return;
        }

        var (final, failing) = Sized(made, set);
        _run(new EditCommand("edit.foundation", d => final.Aggregate(d, (x, f) => FoundationEdits.Set(f).Apply(x)), final.Count));
        Error = failing.Count == 0 ? "" : _l.Format("foundations.generate.failing", string.Join(", ", failing));
        // Pilares próximos: sapatas geradas uma a uma podem se invadir (teste do prédio de 8 pavimentos, 26/12).
        var generated = final.Select(f => f.Id).ToHashSet();
        var overlaps = FoundationChecks.Overlaps(ModelBridge.ToModel(_document with { Foundations = _document.Foundations.RemoveAll(f => generated.Contains(f.Id)).AddRange(final) })).Where(o => generated.Contains(o.A) || generated.Contains(o.B)).ToList();
        if (overlaps.Count > 0)
            Error = string.Join(" ", new[] { Error, _l.Format("foundations.generate.overlap", string.Join(", ", overlaps.Select(o => $"{o.A}–{o.B}"))) }.Where(x => x.Length > 0));
        // A primeira sapata gerada fica escolhida, já com as reações: Verificar logo em seguida funciona (primeiro uso, 26/12).
        if (Saved.FirstOrDefault(x => x.Value.Id == final[0].Id) is { } first)
            SelectedSaved = first;
        // Depois da escolha, que limpa o resumo: antes o "geradas e ajustadas" nunca aparecia (percurso de novato, 26/12).
        Summary = _l.Format("foundations.generate.done", final.Count);
    }

    /// <summary>Sapatas de partida (pilar mais 20 cm de cada lado, malha φ 12,5 c/ 15) com os materiais, o solo e o aterro dos campos; nulo sem números neles.</summary>
    private List<Foundation>? StartFootings(IEnumerable<(int Id, int Node, (double Ap, double Bp) Column)> places)
    {
        if (Parse(Fck) is not (> 0 and var fck) || Parse(Cover) is not (> 0 and var cover) || Parse(Soil) is not (> 0 and var soil))
            return null;
        var friction = Parse(SoilFriction);
        // O aterro digitado vai junto (passeio do galpão IBLab, 26/12: as sapatas geradas saíam sem ele).
        var (fill, fillWeight) = (Parse(FillHeight) is > 0 and var h ? h : (double?)null, Parse(FillUnitWeight) is > 0 and var w ? w : (double?)null);
        FoundationBars Mesh(string position, double width) => new(position, 0.0125, (int)Math.Floor((width - 2 * cover) / 0.15) + 1, 0.15);
        return [.. places.Select(x =>
        {
            var (ap, bp) = x.Column;
            var (a, b) = (Math.Round(Math.Max(ap + 0.4, 0.6), 2), Math.Round(Math.Max(bp + 0.4, 0.6), 2));
            return new Foundation(x.Id, FoundationKind.Footing, [new(x.Node, ap, bp)], a, b, 0.4, cover, fck * 1000)
            {
                SoilPressure = soil, SoilFriction = friction, Bars = [Mesh("a", b), Mesh("b", a)],
                FillHeight = fill, FillUnitWeight = fill is null ? null : fillWeight,
            };
        })];
    }

    /// <summary>As sapatas ajustadas às reações do cálculo, com lados de 5 em 5 cm e rígidas, e os números das que não chegam a atender.</summary>
    private (List<Foundation> Final, List<int> Failing) Sized(IReadOnlyList<Foundation> made, ResultSet set)
    {
        var model = ModelBridge.ToModel(_document with { Foundations = [.. made] });
        var resized = FoundationChecks.Resize(model, set).ToDictionary(r => r.Before.Id);
        // Lados arredondados para cima, de 5 em 5 cm, para a forma (maior que o ajustado: continua atendendo).
        static double Up(double v) => Math.Ceiling(Math.Round(v / 0.05, 6)) * 0.05;
        var final = made.Select(f => resized.TryGetValue(f.Id, out var r) ? r.After : f)
            .Select(f => Rigid(f with { A = Math.Round(Up(f.A), 2), B = Math.Round(Up(f.B), 2) })).ToList();
        // Arredondar os lados deixa a malha curta para a largura nova: mais uma passada do ajuste refaz as barras.
        var again = FoundationChecks.Resize(ModelBridge.ToModel(_document with { Foundations = [.. final] }), set)
            .ToDictionary(r => r.Before.Id);
        final = [.. final.Select(f => again.TryGetValue(f.Id, out var r) && r.Ok ? r.After : f)];
        // O lado maior pede altura maior para a sapata seguir rígida (senão sai do modelo de bielas e fica sem verificar).
        static Foundation Rigid(Foundation f)
        {
            var c = f.Columns[0];
            while (!SpreadFooting.IsRigid(f.A, f.B, c.Ap, c.Bp, f.H))
                f = f with { H = Math.Round(f.H + 0.05, 6) };
            return f;
        }
        return (final, resized.Values.Where(r => !r.Ok).Select(r => r.Before.Id).ToList());
    }

    [RelayCommand(CanExecute = nameof(CanApplyResize))]
    private void ApplyResize()
    {
        var after = _resizes.Where(r => r.Changed).Select(r => r.After).ToList();
        _run?.Invoke(new EditCommand("edit.foundation", d => after.Aggregate(d, (x, f) => FoundationEdits.Set(f).Apply(x)), after.Count));
        Resizes.Clear();
        _resizes = [];
        CanApplyResize = false;
    }
}

public sealed record FootingResizeRow(string Text, bool Ok);
