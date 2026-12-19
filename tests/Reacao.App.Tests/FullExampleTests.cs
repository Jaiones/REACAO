using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Exemplo do comando Abrir exemplo (pedido do João, 19/12): o galpão de aço com mezanino de concreto, para mostrar as
/// funções que já estão no programa. Confere que cada uma está no arquivo e que o modelo calcula.
/// </summary>
public sealed class FullExampleTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Open_example_command_brings_every_feature_and_the_model_runs()
    {
        Assert.True(_s.Vm.Registry.Run("file.openExample"));
        await _s.Vm.LastOperation;
        var d = _s.Vm.Session.Document;

        // Aço com tirantes, concreto com laje e parede, ligação de aço.
        Assert.Contains(d.Members.Values, m => m.AxialLimit == AxialLimit.TensionOnly);
        Assert.Contains(d.Members.Values, m => m.Material.Kind == MaterialKind.CastInPlaceConcrete);
        Assert.Contains(d.Plates.Values, p => p.Kind == PlateKind.Slab);
        Assert.Contains(d.Plates.Values, p => p.Kind == PlateKind.Wall);
        Assert.Single(d.Connections);
        // Critérios por tipo de barra, aço e concreto, todas as barras ligadas.
        Assert.All(d.Members.Values, m => Assert.NotNull(m.Criterion));
        Assert.Contains(d.DesignCriteria, c => c.Material == MaterialKind.Steel);
        Assert.Contains(d.DesignCriteria, c => c.Material == MaterialKind.CastInPlaceConcrete);
        // Cargas: cor por caso, vento NBR 6123 gerado pelos panos, sismo NBR 15421 e combinações da NBR 8681.
        Assert.Contains(d.LoadCases, c => c.Color is not null);
        Assert.Equal(8, d.LoadCases.Count(c => c.WindOrigin is not null));
        Assert.NotNull(d.Wind);
        Assert.Equal(6, d.LoadPanels.Count);
        Assert.Single(d.SeismicCases);
        Assert.NotEmpty(d.Combinations);
        // Imperfeição, eixos e níveis.
        Assert.NotNull(d.Analysis.Imperfection);
        Assert.NotEmpty(d.GridAxes);
        Assert.NotEmpty(d.Levels);

        await _s.Vm.RunAnalysisAsync();
        Assert.Equal(ResultsState.Available, _s.Vm.Results);
        await _s.Vm.RunModeAnalysisAsync(ResultKind.Mode);
        Assert.Contains(_s.Vm.LastResults.States, s => s.Kind == ResultKind.Seismic);
        Assert.Contains(_s.Vm.LastResults.States, s => s.Kind == ResultKind.Mode);
        Assert.DoesNotContain(_s.Vm.LastResults.Messages, m => m.Severity == MessageSeverity.Error);

        // Verificação de aço (NBR 8800) de ponta a ponta: só as barras de aço, todas com perfil de catálogo.
        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        var rows = _s.Vm.MemberChecks!.Rows;
        Assert.Equal(d.Members.Values.Count(m => m.Material.Kind == MaterialKind.Steel), rows.Count);
        // Os perfis I/H (pilares e vigas W) verificam de fato; U laminado e cantoneira ainda não estão na fachada.
        Assert.All(rows.Where(r => r.Section.StartsWith('W')), r => Assert.NotEqual(Reacao.Codes.Design.CheckStatus.NotChecked, r.Result.Status));
        Assert.DoesNotContain(rows, r => r.Result.Notes.Any(n => n.Id == "SECAO_SEM_CATALOGO"));
    }
}
