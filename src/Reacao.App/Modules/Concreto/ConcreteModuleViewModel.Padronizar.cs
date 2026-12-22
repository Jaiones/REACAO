using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Concrete;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Concreto;

/// <summary>Um grupo da padronização: tipo, quantidade e números das peças.</summary>
public sealed record StandardRow(string Kind, int Count, string Ids);

/// <summary>
/// Padronização das armaduras por grupo (ConcreteMemberDesigner.Standardize, #923), opcional: o usuário ajusta a folga,
/// vê os grupos e o aço antes e depois, e só então grava (formatos 24 e 26).
/// </summary>
public sealed partial class ConcreteModuleViewModel
{
    [ObservableProperty] private string _standardSpread = "25";
    [ObservableProperty] private string _standardText = "";
    [ObservableProperty] private bool _canApplyStandard;
    private EditCommand? _standard;

    public ObservableCollection<StandardRow> StandardGroups { get; } = [];

    partial void OnStandardSpreadChanged(string value) => ClearStandard();

    private void ClearStandard()
    {
        StandardGroups.Clear();
        (_standard, CanApplyStandard, StandardText) = (null, false, "");
    }

    /// <summary>Monta os grupos e compara o aço do modelo com e sem a padronização, sem gravar.</summary>
    [RelayCommand]
    private void Standardize()
    {
        ClearStandard();
        var set = _results();
        if (!set.HasResults)
        {
            StandardText = _l["concreteModule.error.noResults"];
            return;
        }

        if (!double.TryParse(StandardSpread.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var spread) || spread < 0 || spread > 200)
        {
            StandardText = _l["concreteModule.standard.invalid"];
            return;
        }

        var forces = new ResultDesignForces(set);
        var model = ModelBridge.ToModel(_document);
        var result = ConcreteMemberDesigner.Standardize(model, forces, spread: spread / 100);
        var groups = result.Groups.Where(g => g.Ids.Count > 1).ToList();
        if (groups.Count == 0)
        {
            StandardText = _l["concreteModule.standard.none"];
            return;
        }

        foreach (var g in groups)
            StandardGroups.Add(new StandardRow(_l["concreteModule.standard.kind." + g.Kind switch { "Pilares" => "column", "Vigas" => "beam", _ => "foundation" }],
                g.Ids.Count, string.Join(", ", g.Ids)));
        _standard = ReinforcementEdits.Standardize(result.Members, result.Foundations);
        var before = ConcreteMemberDesigner.Quantities(model, forces).SteelMass;
        var after = ConcreteMemberDesigner.Quantities(ModelBridge.ToModel(_standard.Apply(_document)), forces).SteelMass;
        string Num(double v, string f) => v.ToString(f, _l.Culture);
        StandardText = _l.Format("concreteModule.standard.summary", groups.Count, Num(before, "0.0"), Num(after, "0.0"),
            Num(before > 0 ? (after / before - 1) * 100 : 0, "+0.0;-0.0;0"));
        CanApplyStandard = _run is not null;
    }

    /// <summary>Grava a padronização calculada; desfazer volta ao que havia.</summary>
    [RelayCommand]
    private void ApplyStandard()
    {
        if (_standard is null || _run is null)
            return;
        _run(_standard);
        var text = _l["concreteModule.standard.saved"];
        ClearStandard();
        StandardText = text;
    }
}
