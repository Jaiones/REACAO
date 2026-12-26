using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>Um tipo de ligação na escolha pelo cálculo: atende ou o motivo, aproveitamento e peso.</summary>
public sealed record RankedRow(string Label, string Status, bool Ok, RankedConnection Choice);

/// <summary>Um encontro igual ao da ligação escolhida (mesmos perfis e face), para levar a escolha até ele.</summary>
public sealed partial class AlikeRow(Junction junction, string label) : ObservableObject
{
    public Junction Junction { get; } = junction;

    public string Label { get; } = label;

    [ObservableProperty]
    private bool _chosen = true;
}

// Escolha automática da ligação por nó (pedido de 26/12, ConnectionChoices do #1192): o programa verifica todos os tipos que
// cabem com os esforços do cálculo e lista do mais leve ao mais pesado; o usuário escolhe, confirma os nós iguais e grava.
public sealed partial class ConnectionsViewModel
{
    public ObservableCollection<RankedRow> Ranked { get; } = [];

    public ObservableCollection<AlikeRow> AlikeJunctions { get; } = [];

    public bool HasAlikeJunctions => AlikeJunctions.Count > 0;

    [ObservableProperty]
    private bool _isRanking;

    [ObservableProperty]
    private string _rankStatus = "";

    private string? _rankedName;

    /// <summary>Verifica os tipos para o encontro da ligação escolhida, fora do fio da tela (os modelos clássicos passam pelos elementos finitos).</summary>
    [RelayCommand]
    private async Task RankChoices()
    {
        Error = "";
        Ranked.Clear();
        AlikeJunctions.Clear();
        _rankedName = null;
        if (Current is not { SupportingMember: > 0 } c)
        {
            RankStatus = _l["connections.rank.noJunction"];
            return;
        }

        var set = _results();
        if (set.Model is null)
        {
            RankStatus = _l["connections.error.noResults"];
            return;
        }

        var model = ModelBridge.ToModel(_document);
        var forces = new ResultDesignForces(set);
        var junction = new Junction(c.Node, c.SupportingMember, c.SupportedMember, c.Face);
        IsRanking = true;
        RankStatus = _l["connections.rank.running"];
        try
        {
            var ranked = await Task.Run(() => ConnectionChoices.Rank(model, forces, junction));
            foreach (var r in ranked)
                Ranked.Add(new RankedRow(LabelOf(r.Name), r.Ok
                    ? _l.Format("connections.rank.ok", (r.Utilization ?? 0).ToString("0.00", _l.Culture), r.Mass.ToString("0.0", _l.Culture))
                    : r.Reason ?? "", r.Ok, r));
            RankStatus = _l.Format("connections.rank.done", ranked.Count(r => r.Ok), ranked.Count);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            RankStatus = "";
            Error = e.Message;
        }
        finally
        {
            IsRanking = false;
        }
    }

    /// <summary>Troca a ligação escolhida pelo tipo da linha e lista os encontros iguais, para o usuário confirmar.</summary>
    [RelayCommand]
    private void UseRanked(RankedRow? row)
    {
        if (row is not { Ok: true } || Current is not { } c)
            return;
        // Só esta ligação: as iguais vêm depois, pela lista que o usuário confirma.
        var keep = ApplyToAlike;
        ApplyToAlike = false;
        var done = ReplaceCurrent(() => row.Choice.Connection.WithId(c.Id));
        ApplyToAlike = keep;
        if (!done)
            return;
        _rankedName = row.Choice.Name;
        AlikeJunctions.Clear();
        var model = ModelBridge.ToModel(_document);
        foreach (var j in ConnectionChoices.Alike(model, new Junction(c.Node, c.SupportingMember, c.SupportedMember, c.Face)))
            AlikeJunctions.Add(new AlikeRow(j, _l.Format("connections.rank.alikeRow", j.Node, j.Supporting, j.Supported)));
        OnPropertyChanged(nameof(HasAlikeJunctions));
        RankStatus = AlikeJunctions.Count == 0 ? _l["connections.rank.used"] : _l.Format("connections.rank.alike", AlikeJunctions.Count);
    }

    /// <summary>Monta o mesmo tipo nos encontros marcados, num só passo de desfazer.</summary>
    [RelayCommand]
    private void ApplyRankedToAlike()
    {
        if (_rankedName is not { } name)
            return;
        var targets = AlikeJunctions.Where(a => a.Chosen).Select(a => a.Junction).ToList();
        if (targets.Count == 0)
            return;
        var made = ConnectionChoices.CopyTo(ModelBridge.ToModel(_document), name, targets);
        if (made.Count > 0 && Execute(() => ConnectionEdits.AddAll(made)))
        {
            RankStatus = _l.Format("connections.rank.copied", made.Count);
            AlikeJunctions.Clear();
            OnPropertyChanged(nameof(HasAlikeJunctions));
        }
    }

    private string LabelOf(string name) => name switch
    {
        nameof(ConnectionKind.ShearPlate) => _l["connections.kind.shearPlate"],
        nameof(ConnectionKind.DoubleAngle) => _l["connections.kind.doubleAngle"],
        nameof(ConnectionKind.EndPlate) => _l["connections.kind.endPlate"],
        _ => _l["connections.classic." + name],
    };
}
