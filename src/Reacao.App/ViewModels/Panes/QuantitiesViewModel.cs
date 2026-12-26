using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Catalogs.Quantities;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Reports;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma linha das tabelas do quantitativo, já formatada (a primeira coluna é o rótulo).</summary>
public sealed record QuantityRow(string Name, string A, string B, string C, string D, string E, string F);

/// <summary>
/// Quantitativo do modelo (5.3b): barras por seção e material (5.3a, <see cref="Quantities"/>) e ligações por chapa,
/// parafuso e solda (<see cref="ConnectionQuantities"/>), com os totais e o CSV. Lê o documento, não precisa de cálculo.
/// </summary>
public sealed partial class QuantitiesViewModel : Document
{
    private readonly Localizer _l;
    private IReadOnlyList<QuantityLine> _members = [];
    private ConnectionTakeoff _connections = new([], [], [], []);
    private IReadOnlyList<PieceLine> _pieces = [];
    private double _steelMass, _planArea;
    private double _rateArea; // lajes de todos os pavimentos ou, sem laje, a planta (a CSV segue com a planta)
    private bool _slabArea;

    public QuantitiesViewModel(Localizer l)
    {
        _l = l;
        Id = "Quantities";
        CanClose = true;
        CanFloat = true;
        Title = l["quantities.title"];
        l.OnLanguageChange(this, () => Title = _l["quantities.title"]);
    }

    public ObservableCollection<QuantityRow> Members { get; } = [];

    /// <summary>Peças iguais: seção, material, comprimento, quantidade e massa.</summary>
    public ObservableCollection<QuantityRow> Pieces { get; } = [];

    public ObservableCollection<QuantityRow> Plates { get; } = [];

    public ObservableCollection<QuantityRow> Bolts { get; } = [];

    public ObservableCollection<QuantityRow> Welds { get; } = [];

    [ObservableProperty]
    private string _message = "";

    /// <summary>Pergunta onde gravar o CSV (nulo: cancelou).</summary>
    public Func<Task<string?>>? PickPath { get; set; }

    public void Refresh(StructuralModel model)
    {
        _members = Quantities.Of(model.Members);
        _connections = ConnectionQuantities.Of(model);
        _pieces = Quantities.Pieces(model.Members, model.Pieces.Select(p => p.Members));
        _steelMass = Quantities.SteelMass(model.Members);
        _planArea = Quantities.PlanArea(model.Members);
        (_rateArea, _slabArea) = Reacao.Editor.Reports.ProjectMemorial.RateArea(model);
        var c = _l.Culture;
        string N(double v, string f = "0.##") => v.ToString(f, c);
        Members.Clear();
        foreach (var q in _members)
            Members.Add(new QuantityRow(q.Section, q.Material, q.Count.ToString(c), N(q.Length), N(q.Volume, "0.###"), N(q.Mass, "0.#"),
                q.PaintArea is { } p ? N(p) : ""));
        Members.Add(new QuantityRow(_l["quantities.total"], "", _members.Sum(q => q.Count).ToString(c), N(_members.Sum(q => q.Length)),
            N(_members.Sum(q => q.Volume), "0.###"), N(_members.Sum(q => q.Mass), "0.#"), N(_members.Sum(q => q.PaintArea ?? 0))));

        Pieces.Clear();
        foreach (var p in _pieces)
            Pieces.Add(new QuantityRow(p.Section, p.Material, N(p.Length, "0.000"), p.Count.ToString(c), N(p.Mass, "0.#"), "", ""));

        Plates.Clear();
        foreach (var p in _connections.Plates)
            Plates.Add(new QuantityRow(N(p.Thickness * 1000, "0.#"), p.Steel, p.Count.ToString(c), N(p.Area, "0.###"), N(p.Mass, "0.#"), "", ""));
        Bolts.Clear();
        foreach (var b in _connections.Bolts)
            Bolts.Add(new QuantityRow(_l[b.Anchor ? "quantities.anchor" : "quantities.bolt"], N(b.Diameter * 1000, "0.#"), b.Grade,
                b.Embedment is { } e ? N(e) : "", b.Count.ToString(c), "", ""));
        Welds.Clear();
        foreach (var w in _connections.Welds)
            Welds.Add(new QuantityRow(N(w.Leg * 1000, "0.#"), N(w.Length), N(w.Mass, "0.##"), "", "", "", ""));

        Message = _l.Format("quantities.summary", N(_members.Sum(q => q.Mass), "0"), N(_connections.SteelMass, "0"), _connections.Bolts.Sum(b => b.Count))
            + (_rateArea > 0 && _steelMass + _connections.SteelMass > 0
                ? " " + _l.Format(_slabArea ? "quantities.rate.slabs" : "quantities.rate", N(_steelMass + _connections.SteelMass, "0"), N(_rateArea, "0.#"), N((_steelMass + _connections.SteelMass) / _rateArea, "0.0"))
                : "")
            + (_connections.Skipped.Count == 0 ? "" : " " + _l.Format("quantities.skipped", string.Join(", ", _connections.Skipped.Select(s => s.Connection))));
    }

    /// <summary>O CSV das tabelas, como sai no Exportar.</summary>
    public string Csv() => QuantitiesCsv.Write(_members, _connections, _pieces, _steelMass, _planArea);

    [RelayCommand]
    private async Task Export()
    {
        if (PickPath is null || await PickPath() is not { } path)
            return;
        try
        {
            await File.WriteAllTextAsync(path, Csv(), new System.Text.UTF8Encoding(true));
            Message = _l.Format("results.export.done", path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = e.Message;
        }
    }
}
