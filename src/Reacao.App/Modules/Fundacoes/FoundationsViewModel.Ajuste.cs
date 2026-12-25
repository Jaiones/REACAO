using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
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
        string Size(Reacao.Core.Model.Foundation f) => $"{Num(f.A)} × {Num(f.B)} × {Num(f.H)} m";
        foreach (var r in _resizes)
            Resizes.Add(new FootingResizeRow(_l.Format("foundations.resize.row", r.Before.Id, Size(r.Before), Size(r.After)), r.Ok));
        if (_resizes.Count == 0)
            Error = _l["foundations.resize.none"];
        CanApplyResize = _run is not null && _resizes.Any(r => r.Changed);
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
