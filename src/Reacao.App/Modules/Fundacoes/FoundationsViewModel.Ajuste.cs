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
/// Sapata mais econômica para as isoladas gravadas (FoundationChecks.Resize, da frente Concreto): a tela
/// mostra as dimensões antes e depois e só grava, num passo de desfazer, quando o usuário aplica.
/// </summary>
public sealed partial class FoundationsViewModel
{
    private IReadOnlyList<FootingResize> _resizes = [];

    /// <summary>Uma linha por sapata ajustada: número, dimensões antes → depois e se passou a atender.</summary>
    public ObservableCollection<FootingResizeRow> Resizes { get; } = [];

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ApplyResizeCommand))] private bool _canApplyResize;

    /// <summary>Sob pilar de concreto, a busca compara altura constante e piramidal; desmarcado, mantém a forma gravada e gera com altura constante.</summary>
    [ObservableProperty] private bool _slopedFootings = true;

    /// <summary>Propõe a sapata mais econômica para cada isolada gravada que não atende ou tem folga; as que já são as mais econômicas não aparecem.</summary>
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
        _resizes = FoundationChecks.Resize(ModelBridge.ToModel(_document), set, SlopedFootings);
        string Size(Foundation f) => $"{Num(f.A)} × {Num(f.B)} × {(f.IsSloped ? Num(f.EdgeHeight!.Value) + "/" : "")}{Num(f.H)} m" + (f.LeverBeam is { } v ? _l.Format("foundations.resize.lever", Num(v.Width), Num(v.Height)) : "");
        string Pedestal(Foundation f) => $"{Num(f.Columns[0].Ap * 100)} × {Num(f.Columns[0].Bp * 100)}";
        // Só a armadura muda: a linha diz as barras, senão parecia "2,35 → 2,35" sem mudança nenhuma.
        string Bars(Foundation f) => string.Join(", ", (f.Bars ?? []).Select(x => $"{x.Position}: {x.Count} φ {Num(x.Diameter * 1000)}"));
        foreach (var r in _resizes)
            Resizes.Add(new FootingResizeRow((Size(r.Before) == Size(r.After) && Bars(r.Before) != Bars(r.After)
                ? _l.Format("foundations.resize.bars", r.Before.Id, Size(r.Before), Bars(r.Before), Bars(r.After))
                : _l.Format("foundations.resize.row", r.Before.Id, Size(r.Before), Size(r.After)))
                + (r.After.Cover == r.Before.Cover ? "" : _l.Format("foundations.resize.cover", Num(r.Before.Cover * 100), Num(r.After.Cover * 100)))
                + (Pedestal(r.After) == Pedestal(r.Before) ? "" : _l.Format("foundations.resize.pedestal", Pedestal(r.Before), Pedestal(r.After))), r.Ok));
        if (_resizes.Count == 0)
            Error = _l["foundations.resize.none"];
        // As que nem estreitando couberam: o aviso vem antes de gravar.
        var after = _resizes.ToDictionary(r => r.Before.Id, r => r.After);
        if (Overlapping(ModelBridge.ToModel(_document), _document.Foundations.Select(f => after.GetValueOrDefault(f.Id) ?? f), _document.Foundations.Select(f => f.Id).ToHashSet()) is { Length: > 0 } overlap)
            Error = overlap;
        CanApplyResize = _run is not null && _resizes.Any(r => r.Changed);
    }

    /// <summary>
    /// Uma sapata isolada em cada apoio que ainda não tem fundação, com fck, cobrimento, σ_adm e atrito dos campos: o pilar
    /// pela seção da barra que chega ao nó, malha inicial de φ 12,5 c/ 15 e a menor sapata que atende. Um passo de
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

        // Diz qual dado falta: "digite números" confundia quem digitou 0 no solo (passeio de erros de uso, 02/01).
        if ((Parse(Soil) is not > 0 ? "foundations.error.soil" : Parse(Fck) is not > 0 ? "foundations.error.fck" : Parse(Cover) is not > 0 ? "foundations.error.cover" : null) is { } bad)
        {
            Error = _l[bad];
            return;
        }

        var taken = _document.Foundations.SelectMany(f => f.Columns.Select(c => c.Node)).Concat(StripFootingChecks.FoundedNodes(ModelBridge.ToModel(_document)).Keys).ToHashSet();
        var id = FoundationEdits.NextId(_document);
        // Só apoio que segura a vertical leva sapata: o nó travado fora do plano (treliça plana da galeria, 10 dos 12 nós) saía
        // com sapata sobreposta e não verificada.
        if (StartFootings(_document.Supports.Where(x => x.Value.Fixes[2] || x.Value.Springs[2] > 0).Select(x => x.Key).Where(n => !taken.Contains(n)).Order().Select(n => (id++, n, ColumnAt(n) ?? (0.2, 0.2)))) is not { } made)
        {
            Error = _l["foundations.error.number"];
            return;
        }

        if (made.Count == 0)
        {
            Error = _l["foundations.generate.none"];
            return;
        }

        var (final, failing) = Sized(made, set, SlopedFootings);
        _run(new EditCommand("edit.foundation", d => final.Aggregate(d, (x, f) => FoundationEdits.Set(f).Apply(x)), final.Count));
        Error = failing.Count == 0 ? "" : _l.Format("foundations.generate.failing", string.Join(", ", failing));
        // Pilares próximos: sapatas geradas uma a uma podem se invadir (teste do prédio de 8 pavimentos, 26/12).
        var generated = final.Select(f => f.Id).ToHashSet();
        if (Overlapping(ModelBridge.ToModel(_document), _document.Foundations.Where(f => !generated.Contains(f.Id)).Concat(final), generated) is { Length: > 0 } overlap)
            Error = string.Join(" ", new[] { Error, overlap }.Where(x => x.Length > 0));
        // A primeira sapata gerada fica escolhida, já com as reações: Verificar logo em seguida funciona (primeiro uso, 26/12).
        if (Saved.FirstOrDefault(x => x.Value.Id == final[0].Id) is { } first)
            SelectedSaved = first;
        // Depois da escolha, que limpa o resumo: antes o "geradas e ajustadas" nunca aparecia (percurso de novato, 26/12).
        Summary = _l.Format("foundations.generate.done", final.Count);
    }

    private string Overlapping(StructuralModel model, IEnumerable<Foundation> foundations, HashSet<int> among) =>
        FoundationChecks.Overlaps(model, foundations).Where(o => among.Contains(o.A) || among.Contains(o.B)).Select(o => $"{o.A}–{o.B}").ToList() is { Count: > 0 } pairs
            ? _l.Format("foundations.generate.overlap", string.Join(", ", pairs)) : "";

    /// <summary>Sapatas de partida (pilar mais 20 cm de cada lado, malha φ 12,5 c/ 15) com os materiais, o solo e o aterro dos campos; nulo sem números neles.</summary>
    private List<Foundation>? StartFootings(IEnumerable<(int Id, int Node, (double Ap, double Bp) Column)> places)
    {
        if (Parse(Fck) is not (> 0 and var fck) || Parse(Cover) is not (> 0 and var cover) || Parse(Soil) is not (> 0 and var soil))
            return null;
        var friction = Parse(SoilFriction);
        // O aterro digitado vai junto (passeio do galpão IBLab, 26/12: as sapatas geradas saíam sem ele).
        var (fill, fillWeight) = (Parse(FillHeight) is > 0 and var h ? h : (double?)null, Parse(FillUnitWeight) is > 0 and var w ? w : (double?)null);
        if (ReadSocket(out var badSocket) is var socket && badSocket)
            return null;
        FoundationBars Mesh(string position, double width) => new(position, 0.0125, (int)Math.Floor((width - 2 * cover) / 0.15) + 1, 0.15);
        return [.. places.Select(x =>
        {
            var (ap, bp) = x.Column;
            var (a, b) = (Math.Round(Math.Max(ap + 0.4, 0.6), 2), Math.Round(Math.Max(bp + 0.4, 0.6), 2));
            // Com cálice nos campos, a sapata nasce em volta do colarinho.
            var outline = socket is null ? 0 : 2 * (socket.Wall + socket.Gap);
            return new Foundation(x.Id, FoundationKind.Footing, [new(x.Node, ap, bp)], a + outline, b + outline, 0.4, cover, fck * 1000)
            {
                SoilPressure = soil, SoilFriction = friction, Bars = [Mesh("a", b + outline), Mesh("b", a + outline)],
                FillHeight = fill, FillUnitWeight = fill is null ? null : fillWeight, Socket = socket,
            };
        })];
    }

    /// <summary>As sapatas dimensionadas pelas reações do cálculo, com lados de 5 em 5 cm e rígidas, e os números das que não chegam a atender.</summary>
    private (List<Foundation> Final, List<int> Failing) Sized(IReadOnlyList<Foundation> made, ResultSet set, bool sloped)
    {
        var sized = FoundationChecks.Resize(ModelBridge.ToModel(_document with { Foundations = _document.Foundations.AddRange(made) }), set, sloped, made.Select(f => f.Id).ToHashSet()).ToDictionary(r => r.Before.Id);
        // A que não volta já é a mais econômica.
        return ([.. made.Select(f => sized.TryGetValue(f.Id, out var r) ? r.After : f)], [.. sized.Values.Where(r => !r.Ok).Select(r => r.Before.Id)]);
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
