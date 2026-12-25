using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

/// <summary>
/// Trabalho que leva minutos (verificação das barras, ligações, memorial): mostra o andamento no cartão de progresso e
/// deixa cancelar. O cancelamento chega como <see cref="OperationCanceledException"/>.
/// </summary>
public interface ILongWork
{
    Task<T> RunAsync<T>(string stage, Func<IProgress<AnalysisProgress>, CancellationToken, T> work);
}

/// <summary>Sem janela (testes, telas soltas): roda em segundo plano, sem cartão nem cancelamento.</summary>
public sealed class DirectWork : ILongWork
{
    public static readonly DirectWork Instance = new();

    public Task<T> RunAsync<T>(string stage, Func<IProgress<AnalysisProgress>, CancellationToken, T> work) =>
        Task.Run(() => work(new Progress<AnalysisProgress>(), CancellationToken.None));
}

/// <summary>Montagem do memorial com andamento e cancelamento (<see cref="Reacao.Editor.Reports.ProjectMemorial.BuildWithProgress"/>).</summary>
public delegate Reacao.Codes.Memorial.ApostilaDocument MemorialBuild(Reacao.Core.Model.StructuralModel model, ResultSet set,
    Reacao.Codes.Memorial.ApostilaLevel level, int? exampleMember, IProgress<AnalysisProgress>? progress, CancellationToken cancellationToken);
