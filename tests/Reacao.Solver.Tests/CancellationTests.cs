using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Cancelamento e progresso nas análises longas (pedido #16 da interface). Não há cálculo novo: as sobrecargas com
/// <see cref="CancellationToken"/> e <see cref="IProgress{T}"/> dão o mesmo resultado das de sempre, informam o
/// andamento entre passos e iterações e param com <see cref="OperationCanceledException"/> quando o cancelamento é
/// pedido.
/// </summary>
public class CancellationTests
{
    /// <summary>Recebe o progresso na mesma linha de execução (o <see cref="Progress{T}"/> do .NET posta depois).</summary>
    private sealed class Recorder(Action<AnalysisProgress>? onReport = null) : IProgress<AnalysisProgress>
    {
        public List<AnalysisProgress> Reports { get; } = new();

        public void Report(AnalysisProgress value)
        {
            Reports.Add(value);
            onReport?.Invoke(value);
        }
    }

    /// <summary>Balanço plano de 3 m em 6 barras, com força transversal na ponta.</summary>
    private static (StructuralModel Model, LoadCase Load, Node Tip) Cantilever()
    {
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, 7).Select(k => model.AddPlaneNode(k + 1, 0.5 * k, 0)).ToArray();
        for (var k = 0; k < 6; k++)
        {
            model.AddMember(Frame(k + 1, nodes[k], nodes[k + 1]));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        return (model, new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -50)), nodes[^1]);
    }

    [Fact]
    public void Grandes_deslocamentos_informam_cada_passo_e_dao_o_mesmo_resultado()
    {
        var (model, load, tip) = Cantilever();
        var recorder = new Recorder();
        var plain = LargeDisplacementAnalysis.Run(model, load, steps: 10);
        var monitored = LargeDisplacementAnalysis.Run(model, load, CancellationToken.None, recorder, steps: 10);

        Assert.Equal(plain[^1].Displacements[tip.Id].Uz, monitored[^1].Displacements[tip.Id].Uz);
        Assert.Equal(Enumerable.Range(1, 10), recorder.Reports.Select(r => r.Step));
        Assert.All(recorder.Reports, r => Assert.Equal("grandes deslocamentos", r.Analysis));
        Assert.Equal(1.0, recorder.Reports[^1].Fraction);
        Assert.Equal(1.0, recorder.Reports[^1].Level!.Value, 12);
    }

    [Fact]
    public void Cancelamento_para_entre_passos()
    {
        var (model, load, _) = Cantilever();
        using var source = new CancellationTokenSource();
        var recorder = new Recorder(r =>
        {
            if (r.Step == 3)
            {
                source.Cancel();
            }
        });

        Assert.Throws<OperationCanceledException>(() => LargeDisplacementAnalysis.Run(model, load, source.Token, recorder, steps: 10));
        // Para logo depois do pedido: no máximo mais uma iteração do passo seguinte, sem informar outro passo.
        Assert.Equal(3, recorder.Reports.Count);
    }

    [Fact]
    public void Token_ja_cancelado_nao_comeca_a_analise()
    {
        var (model, load, _) = Cantilever();
        var recorder = new Recorder();
        Assert.Throws<OperationCanceledException>(() => PDeltaAnalysis.Run(model, load, new CancellationToken(true), recorder));
        Assert.Empty(recorder.Reports);
    }

    [Fact]
    public void Historico_no_tempo_informa_os_passos_e_pode_ser_cancelado()
    {
        var (model, _, tip) = Cantilever();
        var options = new TimeHistoryOptions
        {
            TimeStep = 0.01,
            Duration = 1.0,
            GroundAcceleration = TimeFunction.Uniform(0.01, Enumerable.Range(0, 101).Select(i => Math.Sin(i * 0.3)).ToArray()),
        };
        var masses = new ModalOptions { NodalMasses = new[] { new NodalMass(tip, 1) { X = 1, Y = 0, Z = 1 } }, MaterialMass = false };
        var recorder = new Recorder();
        var plain = TimeHistoryAnalysis.RunDirect(model, options, masses);
        var monitored = TimeHistoryAnalysis.RunDirect(model, options, CancellationToken.None, recorder, masses);

        Assert.Equal(plain.History(r => r.Displacement(tip.Id).Uz), monitored.History(r => r.Displacement(tip.Id).Uz));
        Assert.Equal(100, recorder.Reports.Count);
        Assert.Equal(0.99, recorder.Reports.Max(r => r.Fraction!.Value), 12);

        using var source = new CancellationTokenSource();
        var stopping = new Recorder(r =>
        {
            if (r.Step == 40)
            {
                source.Cancel();
            }
        });
        Assert.Throws<OperationCanceledException>(() => TimeHistoryAnalysis.RunDirect(model, options, source.Token, stopping, masses));
        Assert.Equal(41, stopping.Reports.Count);
    }

    [Fact]
    public void Modal_informa_as_iteracoes_sem_total_e_da_o_mesmo_resultado()
    {
        // Pórtico com mais de 600 incógnitas, para a modal usar a iteração de subespaços.
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, 121).Select(k => model.AddNode(k + 1, 0, 0, 0.1 * k)).ToArray();
        for (var k = 0; k < 120; k++)
        {
            model.AddMember(Frame3(k + 1, nodes[k], nodes[k + 1]));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var masses = new ModalOptions { NodalMasses = nodes.Skip(1).Select(n => new NodalMass(n, 0.1)).ToArray(), MaterialMass = false };
        var recorder = new Recorder();
        var plain = ModalAnalysis.Run(model, 4, masses);
        var monitored = ModalAnalysis.Run(model, 4, CancellationToken.None, recorder, masses);

        Assert.Equal(plain.Modes.Select(m => m.Period), monitored.Modes.Select(m => m.Period));
        Assert.NotEmpty(recorder.Reports);
        Assert.All(recorder.Reports, r =>
        {
            Assert.Equal("modal", r.Analysis);
            Assert.Null(r.Fraction);
        });
    }

    [Fact]
    public void Construcao_em_etapas_informa_cada_etapa_e_para_no_cancelamento()
    {
        var (model, load, _) = Cantilever();
        var stages = new[]
        {
            new ConstructionStage("1") { Add = model.Members.ToArray(), Loads = load },
            new ConstructionStage("2") { Loads = load },
        };
        var recorder = new Recorder();
        StagedConstructionAnalysis.Run(model, stages, CancellationToken.None, recorder);
        Assert.Equal(new[] { 0, 1 }, recorder.Reports.Select(r => r.Step));
        Assert.All(recorder.Reports, r => Assert.Equal("construção em etapas", r.Analysis));

        using var source = new CancellationTokenSource();
        var stopping = new Recorder(_ => source.Cancel());
        Assert.Throws<OperationCanceledException>(() => StagedConstructionAnalysis.Run(model, stages, source.Token, stopping));
        Assert.Single(stopping.Reports);
    }

    [Fact]
    public void Analise_chamada_por_dentro_herda_o_cancelamento_mas_nao_o_progresso()
    {
        // Uma análise com cancelamento e progresso que chama outra pela sobrecarga de sempre (o caso da 2ª ordem
        // numa combinação dentro de um fluxo maior): a de dentro confere o cancelamento de fora, mas não informa
        // passos a quem chamou a de fora.
        var (model, load, _) = Cantilever();
        using var source = new CancellationTokenSource();
        var recorder = new Recorder();
        using (AnalysisScope.Enter("fluxo", source.Token, recorder))
        {
            LargeDisplacementAnalysis.Run(model, load, steps: 5);
            Assert.Empty(recorder.Reports);
            source.Cancel();
            Assert.Throws<OperationCanceledException>(() => LargeDisplacementAnalysis.Run(model, load, steps: 5));
        }

        // Fora do contexto, nada mais é conferido.
        LargeDisplacementAnalysis.Run(model, load, steps: 5);
    }
}
