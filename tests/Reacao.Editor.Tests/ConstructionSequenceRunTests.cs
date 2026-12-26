using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Efeito construtivo no cálculo da tela (<see cref="AnalysisSettings.ConstructionSequence"/>): o caso permanente é
/// aplicado pavimento a pavimento e as combinações lineares somam os incrementos dele (Fintel, Ghosh e Iyengar,
/// Column Shortening in Tall Structures: Prediction and Compensation, PCA, 1987).
/// </summary>
public sealed class ConstructionSequenceRunTests
{
    private static ResultSet Run(bool sequence, bool permanent = true)
    {
        var model = LargeCombinationTimingTests.Building(n: 3, floors: 4);
        if (permanent)
            model.LoadCases.Single(c => c.Name == "G").Nature = LoadNature.Permanent;
        model.Analysis = model.Analysis with { ConstructionSequence = sequence };
        return AnalysisRunner.Run(ModelBridge.FromModel(model), 1);
    }

    [Fact]
    public void Caso_permanente_entra_por_pavimento_e_a_combinacao_soma_as_etapas()
    {
        var on = Run(true);
        var off = Run(false);
        IResultState State(ResultSet set, string name) => set.States.Single(s => s.Name == name).State!;

        Assert.IsType<CombinedResult>(State(on, "G"));
        Assert.Contains(on.Messages, m => m.Code == "EFEITO_CONSTRUTIVO");
        Assert.DoesNotContain(off.Messages, m => m.Code == "EFEITO_CONSTRUTIVO");

        // Nó do topo (canto, 4º pavimento): com as etapas desce menos, porque os pilares de cima não encurtam com o
        // peso dos andares de baixo. O 1º pavimento desce o mesmo nos dois (a carga que passa por ele é a mesma).
        const int top = 1 + 3 * 3 * 4, first = 1 + 3 * 3;
        var gOn = State(on, "G");
        var gOff = State(off, "G");
        Assert.True(Math.Abs(gOn.Displacement(top).Uz) < 0.8 * Math.Abs(gOff.Displacement(top).Uz));
        Assert.Equal(gOff.Displacement(first).Uz, gOn.Displacement(first).Uz, 0.05 * Math.Abs(gOff.Displacement(first).Uz));

        // Reação total igual nos dois e a combinação linear soma as etapas: 1,4·G(etapas) + 1,4·Q.
        var q = State(on, "Q");
        var combination = State(on, "ELU G+Q");
        Assert.Equal(1.4 * gOn.Displacement(top).Uz + 1.4 * q.Displacement(top).Uz, combination.Displacement(top).Uz, 1e-12);
        var total = Enumerable.Range(1, 9).Sum(i => gOn.Reaction(i).Fz);
        Assert.Equal(60.0 * 9 * 4, total, 1e-6);
    }

    [Fact]
    public void Efeito_construtivo_sem_caso_permanente_avisa()
    {
        // Achado do prédio de Araújo (Curso de Concreto Armado, 4. ed., 2021): com o peso num caso sem natureza, a opção
        // ligada dava o mesmo resultado que desligada, sem aviso.
        var set = Run(true, permanent: false);
        Assert.Contains(set.Messages, m => m.Code == "EFEITO_CONSTRUTIVO_SEM_EFEITO" && m.Severity == MessageSeverity.Warning);
        Assert.DoesNotContain(set.Messages, m => m.Code == "EFEITO_CONSTRUTIVO");
        Assert.DoesNotContain(Run(true).Messages, m => m.Code == "EFEITO_CONSTRUTIVO_SEM_EFEITO");
        Assert.DoesNotContain(Run(false, permanent: false).Messages, m => m.Code == "EFEITO_CONSTRUTIVO_SEM_EFEITO");
    }
}
