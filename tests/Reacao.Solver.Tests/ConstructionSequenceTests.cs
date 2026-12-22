using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Efeito construtivo (carga permanente aplicada pavimento a pavimento). Fonte: Fintel, Ghosh e Iyengar, Column
/// Shortening in Tall Structures: Prediction and Compensation, PCA, 1987 — o nó do pavimento j só acumula o
/// encurtamento das etapas j em diante; e o princípio da superposição por etapas (Martha, Métodos Básicos da Análise
/// de Estruturas, cap. 4).
/// </summary>
public class ConstructionSequenceTests
{
    private const double H = 3, P = 100;

    /// <summary>Pilar de n pavimentos com carga P em cada nível, apoiado na base.</summary>
    private static (StructuralModel Model, LoadCase Case, Node[] Levels, Member[] Columns) Stack(int n, bool selfWeight = false)
    {
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, n + 1).Select(i => model.AddPlaneNode(i + 1, 0, i * H)).ToArray();
        var material = selfWeight ? new Material("aço", E, 78.5) : Steel;
        var columns = Enumerable.Range(0, n).Select(i => model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], PlaneSection, material))).ToArray();
        model.AddSupport(Support.Fixed(nodes[0]));
        var lc = new LoadCase("G", selfWeight) { Nature = LoadNature.Permanent };
        if (!selfWeight)
        {
            foreach (var node in nodes.Skip(1))
            {
                lc.Add(new NodalLoad(node, Fz: -P));
            }
        }

        model.AddLoadCase(lc);
        return (model, lc, nodes, columns);
    }

    private static double[] Elevations(int n) => Enumerable.Range(1, n).Select(i => i * H).ToArray();

    /// <summary>
    /// Nível j de n: com o efeito construtivo, u_j = −(n − j + 1)·j·P·h/EA (cada etapa i ≥ j encurta os j trechos de
    /// baixo); carregado de uma vez, u_j = −Σ_{s≤j} (n − s + 1)·P·h/EA. Os esforços normais são os mesmos (isostático).
    /// </summary>
    [Fact]
    public void Pilar_de_pavimentos_encurta_so_com_o_peso_de_cima()
    {
        const int n = 4;
        var (model, lc, nodes, columns) = Stack(n);
        var staged = ConstructionSequence.Run(model, lc, Elevations(n));
        var direct = LinearStaticAnalysis.Run(model, lc);
        for (var j = 1; j <= n; j++)
        {
            Near(-(n - j + 1) * j * P * H / EA, staged.Displacement(nodes[j].Id).Uz);
            Near(-Enumerable.Range(1, j).Sum(s => n - s + 1) * P * H / EA, direct.Displacement(nodes[j].Id).Uz);
            Near(-(n - j + 1) * P, staged.InternalForcesAt(columns[j - 1].Id, H / 2).N);
        }

        Near(n * P, staged.Reaction(nodes[0].Id).Fz);
    }

    /// <summary>
    /// Peso próprio pelo efeito construtivo: vira carga de cada pilar na etapa em que ele entra. Reação = γ·A·n·h e
    /// normal na base do pilar de baixo = −γ·A·n·h; o topo do pilar de cima só desce com o peso dele: γ·A·h²/(2·EA)
    /// mais o encurtamento dos de baixo na mesma etapa (n − 1)·γ·A·h·h/EA.
    /// </summary>
    [Fact]
    public void Peso_proprio_entra_com_cada_pavimento()
    {
        const int n = 3;
        var (model, lc, nodes, columns) = Stack(n, selfWeight: true);
        var staged = ConstructionSequence.Run(model, lc, Elevations(n));
        var w = 78.5 * A;
        Near(w * n * H, staged.Reaction(nodes[0].Id).Fz);
        Near(-w * n * H, staged.InternalForcesAt(columns[0].Id, 0).N, relative: 1e-9);
        Near(-(w * H * H / 2 + (n - 1) * w * H * H) / EA, staged.Displacement(nodes[n].Id).Uz);
    }

    /// <summary>
    /// Combinação de dois casos permanentes em etapas e um variável comum: cada caso entra com os seus incrementos e o
    /// esforço do pilar de cima soma os dois (a regra "desde que a barra entrou" vale dentro de cada caso).
    /// </summary>
    [Fact]
    public void Combinacao_soma_casos_em_etapas()
    {
        const int n = 3;
        var (model, g1, nodes, columns) = Stack(n);
        var g2 = new LoadCase("G2") { Nature = LoadNature.Permanent };
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        foreach (var node in nodes.Skip(1))
        {
            g2.Add(new NodalLoad(node, Fz: -2 * P));
            q.Add(new NodalLoad(node, Fz: -P));
        }

        model.AddLoadCase(g2);
        model.AddLoadCase(q);
        var c = new LoadCombination("ELU", new[] { (g1, 1.4), (g2, 1.4), (q, 1.5) });
        var staged = new Dictionary<LoadCase, CombinedResult>
        {
            [g1] = ConstructionSequence.Run(model, g1, Elevations(n)),
            [g2] = ConstructionSequence.Run(model, g2, Elevations(n)),
        };
        var result = CombinationAnalysis.Run(model, [c], staged: staged)[0];
        var qDirect = LinearStaticAnalysis.Run(model, q);
        Near(-(1.4 * 3 + 1.5) * P, result.InternalForcesAt(columns[^1].Id, H / 2).N);
        Near(-(1.4 * 3 + 1.5) * n * P, result.InternalForcesAt(columns[0].Id, H / 2).N);
        Near(1.4 * 3 * -n * P * H / EA + 1.5 * qDirect.Displacement(nodes[n].Id).Uz, result.Displacement(nodes[n].Id).Uz);
    }

    /// <summary>
    /// Lajes em casca: prédio de dois pavimentos (quatro pilares e uma laje por nível). Pela superposição por etapas,
    /// o deslocamento de cada nó é o da 1ª etapa (só o 1º pavimento, com a carga dele) somado ao do prédio inteiro com
    /// a carga do 2º; a laje de cima não sente a 1ª etapa.
    /// </summary>
    [Fact]
    public void Lajes_entram_com_o_pavimento()
    {
        StructuralModel Build(int storeys, out LoadCase lc, out Dictionary<int, ShellElement[]> slabs)
        {
            var model = new StructuralModel();
            var mat = new Material("concreto", 25e6, 0, 25e6 / 2.4);
            var section = new Section("pilar", 0.09, 6.75e-4, 6.75e-4, 1.1e-3);
            var id = 0;
            Node[,,] grid = new Node[storeys + 1, 3, 3];
            for (var k = 0; k <= storeys; k++)
            {
                for (var i = 0; i < 3; i++)
                {
                    for (var j = 0; j < 3; j++)
                    {
                        grid[k, i, j] = model.AddNode(++id, 2.0 * i, 2.0 * j, k * H);
                    }
                }
            }

            // Nós da base sem pilar ficam presos (não tocam elemento nenhum).
            foreach (var node in Enumerable.Range(0, 9).Select(x => grid[0, x / 3, x % 3]))
            {
                model.AddSupport(Support.Fixed(node));
            }

            foreach (var (i, j) in new[] { (0, 0), (0, 2), (2, 0), (2, 2) })
            {
                for (var k = 0; k < storeys; k++)
                {
                    model.AddMember(new Member(100 * (k + 1) + 10 * i + j, grid[k, i, j], grid[k + 1, i, j], section, mat));
                }
            }

            lc = new LoadCase("G") { Nature = LoadNature.Permanent };
            slabs = new Dictionary<int, ShellElement[]>();
            var shellId = 0;
            for (var k = 1; k <= storeys; k++)
            {
                var list = new List<ShellElement>();
                for (var i = 0; i < 2; i++)
                {
                    for (var j = 0; j < 2; j++)
                    {
                        var sh = model.AddShell(new ShellElement(++shellId, grid[k, i, j], grid[k, i + 1, j], grid[k, i + 1, j + 1], grid[k, i, j + 1], 0.12, mat));
                        lc.Add(new ShellPressure(sh, -5 * k, ShellLoadDirection.GlobalZ));
                        list.Add(sh);
                    }
                }

                slabs[k] = list.ToArray();
            }

            model.AddLoadCase(lc);
            return model;
        }

        var full = Build(2, out var g, out var slabs);
        var staged = ConstructionSequence.Run(full, g, [H, 2 * H]);

        var first = Build(1, out var g1, out _);
        var stage1 = LinearStaticAnalysis.Run(first, g1);
        var top = new LoadCase("2º");
        foreach (var sh in slabs[2])
        {
            top.Add(new ShellPressure(sh, -10, ShellLoadDirection.GlobalZ));
        }

        var stage2 = LinearStaticAnalysis.Run(full, top);
        // Nó central de cada laje (ids na grade 3×3 de cada nível: 5, 14, 23).
        Near(stage1.Displacement(14).Uz + stage2.Displacement(14).Uz, staged.Displacement(14).Uz, relative: 1e-9);
        Near(stage2.Displacement(23).Uz, staged.Displacement(23).Uz, relative: 1e-9);
        Near(stage1.Shell(1).Mx + stage2.Shell(1).Mx, staged.Shell(1).Mx, relative: 1e-9, absolute: 1e-9);
        Near(stage2.Shell(5).Mx, staged.Shell(5).Mx, relative: 1e-9, absolute: 1e-9);
        Near(5 * 16 + 10 * 16, Enumerable.Range(1, 9).Sum(i => staged.Reaction(i).Fz), relative: 1e-9);
    }
}
