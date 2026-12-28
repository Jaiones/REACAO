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
    private static ResultSet Run(bool sequence, bool permanent = true, bool pDelta = false, double middle = 0)
    {
        var model = LargeCombinationTimingTests.Building(n: 3, floors: 4);
        // Vigas carregadas e pilar do meio com mais carga: ele encurta mais que os vizinhos e alivia as vigas que apoia.
        if (middle > 0)
        {
            var g = model.LoadCases.Single(c => c.Name == "G");
            foreach (var node in model.Nodes.Where(x => x is { X: 6, Y: 6, Z: > 0 }).ToList())
                g.Add(new NodalLoad(node, Fz: -middle));
            foreach (var beam in model.Members.Where(m => m.Start.Z == m.End.Z).ToList())
                g.Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -10, -10));
        }

        model.Analysis = model.Analysis with { PDelta = model.Analysis.PDelta with { Enabled = pDelta } };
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

    /// <summary>
    /// Com P-Delta a combinação perdia o efeito construtivo, justo nos prédios altos (A. Kimura, Informática Aplicada em Estruturas de
    /// Concreto Armado, PINI, 2007, p. 268–279). Agora leva a diferença de 1ª ordem entre as etapas e a carga de uma vez.
    /// </summary>
    [Fact]
    public void Combinacao_com_P_Delta_leva_o_efeito_construtivo()
    {
        const int top = 1 + 3 * 3 * 4;
        IResultState State(ResultSet set, string name) => set.States.Single(s => s.Name == name).State!;
        var (staged, once, linear) = (Run(true, pDelta: true), Run(false, pDelta: true), Run(true));
        var (a, b) = (State(staged, "ELU G+Q"), State(once, "ELU G+Q"));
        var difference = 1.4 * (State(linear, "G").Displacement(top).Uz - State(Run(false), "G").Displacement(top).Uz);
        Assert.True(difference > 0);
        Assert.Equal(b.Displacement(top).Uz + difference, a.Displacement(top).Uz, 1e-9);
        Assert.Equal(State(linear, "ELU G+Q").Displacement(top).Uz, a.Displacement(top).Uz, 0.02 * Math.Abs(a.Displacement(top).Uz));
        // A diferença não tem carga externa: a reação total não muda. O esforço de uma viga do topo segue a soma linear.
        Assert.Equal(Enumerable.Range(1, 9).Sum(i => b.Reaction(i).Fz), Enumerable.Range(1, 9).Sum(i => a.Reaction(i).Fz), 1e-6);
        const int beam = 83; // viga do último pavimento (o trecho inicial guarda o número da barra)
        var (l, p) = (State(linear, "ELU G+Q").InternalForcesAt(beam, 0).My, a.InternalForcesAt(beam, 0).My);
        Assert.Equal(l, p, 0.03 * Math.Abs(l) + 0.05);
        Assert.DoesNotContain(staged.Messages, m => m.Code == "EFEITO_CONSTRUTIVO_SO_LINEAR");
        // Sem o efeito, alguma viga saía com momento menor: por isso o aviso ao abrir (correção 90). Com a mesma carga em todos
        // os pilares as vigas não dobram, e a razão era de arredondamentos (1e-14 kN·m): aqui o pilar do meio leva mais.
        (staged, a, b) = (Run(true, pDelta: true, middle: 200), null!, State(Run(false, pDelta: true, middle: 200), "ELU G+Q"));
        a = State(staged, "ELU G+Q");
        double Moment(IResultState s, int id) => Math.Abs(s.InternalForcesAt(id, 0).My);
        var beams = staged.Model!.Members.Where(m => Math.Abs(m.StartPoint.Z - m.EndPoint.Z) < 1e-6).ToList();
        var largest = beams.Max(m => Moment(b, m.Id));
        var ratio = beams.Where(m => Moment(b, m.Id) > 0.3 * largest).Max(m => Moment(a, m.Id) / Moment(b, m.Id));
        Assert.True(largest > 1, $"{largest:F3}");
        Assert.True(ratio > 1.05, $"{ratio:F3}; maior {largest:F3}; {string.Join(' ', beams.Select(m => $"{m.StartPoint.Z:F0}:{Moment(b, m.Id):F2}/{Moment(a, m.Id):F2}"))}");
    }
}
