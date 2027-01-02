using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Core.Model;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>Cálice do pilar pré-moldado nos campos da janela (formato 70, ADR 0294); embutimento vazio = sem cálice.</summary>
public sealed partial class FoundationsViewModel
{
    [ObservableProperty] private string _socketEmbedment = "";
    [ObservableProperty] private string _socketWall = "0,20";
    [ObservableProperty] private string _socketGap = "0,05";

    /// <summary>Na ordem de <see cref="SocketInterface"/>; começa na rugosa, a de execução mais comum.</summary>
    [ObservableProperty] private int _socketInterfaceIndex = (int)SocketInterface.Rough;

    private void ShowSocket(FoundationSocket? socket)
    {
        SocketEmbedment = socket is null ? "" : Num(socket.Embedment);
        if (socket is not null)
            (SocketWall, SocketGap, SocketInterfaceIndex) = (Num(socket.Wall), Num(socket.Gap), (int)socket.Interface);
    }

    /// <summary>O cálice dos campos, nulo sem embutimento; <paramref name="bad"/> com número inválido.</summary>
    private FoundationSocket? ReadSocket(out bool bad)
    {
        bad = false;
        if (!IsCentered || SocketEmbedment.Trim().Length == 0)
            return null;
        if (Parse(SocketEmbedment) is { } depth && Parse(SocketWall) is { } wall && Parse(SocketGap) is { } gap && SocketInterfaceIndex >= 0)
            return new(depth, wall, gap, (SocketInterface)SocketInterfaceIndex);
        bad = true;
        return null;
    }
}
