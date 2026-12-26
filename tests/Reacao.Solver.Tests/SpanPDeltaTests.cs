using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// P-δ dentro do vão nos esforços de 2ª ordem: com poucas barras, o momento no meio do vão inclui o esforço normal
/// vezes a flecha da própria barra, e não só a cúbica das pontas.
/// </summary>
public class SpanPDeltaTests
{
    /// <summary>
    /// Viga-coluna biapoiada (L = 6 m) com carga uniforme q e compressão P = 0,6·Pcr em 1, 2, 4 e 8 barras: momento
    /// M(x) = (q/k²)·[cos(k·(L/2 − x))/cos(kL/2) − 1], k = √(P/EI) (Timoshenko e Gere, Theory of Elastic Stability,
    /// 2ª ed., seção 1.11), conferido em L/8, L/4, 3L/8 e L/2. Antes, numa barra só, o erro no meio era de 22%.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void Viga_coluna_comprimida_com_poucas_barras(int elements)
    {
        const double l = 6, q = 4;
        var p = 0.6 * Math.PI * Math.PI * EI / (l * l);
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, elements + 1).Select(i => model.AddPlaneNode(i + 1, l * i / elements, 0)).ToArray();
        var lc = new LoadCase("q + P").Add(new NodalLoad(nodes[^1], Fx: -p));
        for (var i = 0; i < elements; i++)
        {
            var m = model.AddMember(Frame(i + 1, nodes[i], nodes[i + 1]));
            lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q));
        }

        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(Support.RollerZ(nodes[^1]));
        var r = PDeltaAnalysis.Run(model, lc);

        var u = l / 2 * Math.Sqrt(p / EI);
        double Exact(double x) => q * EI / p * (Math.Cos(u - Math.Sqrt(p / EI) * x) / Math.Cos(u) - 1);
        double At(double x)
        {
            var h = l / elements;
            var k = Math.Min((int)(x / h), elements - 1);
            return r.InternalForcesAt(k + 1, x - k * h).My;
        }

        // Uma barra: a solução da viga-coluna dentro da barra. Mais barras: o erro que sobra é o do momento nos nós da
        // rigidez geométrica cúbica (0,7% com duas barras, 0,05% com quatro).
        var tolerance = elements switch { 1 => 1e-4, 2 => 1e-2, 4 => 1e-3, _ => 1e-4 };
        foreach (var x in new[] { l / 8, l / 4, 3 * l / 8, l / 2 })
        {
            Near(Exact(x), At(x), relative: tolerance);
        }
    }

    /// <summary>
    /// Viga-coluna biapoiada numa barra só com compressão bem pequena, abaixo de 1/1000 da carga de Euler (P = 0,0008·Pcr):
    /// a linha elástica do vão não é refeita (fica a cúbica das pontas) e o momento no meio continua a 0,1% do exato de
    /// Timoshenko e Gere (Theory of Elastic Stability, 2ª ed., seção 1.11). Logo acima (0,002·Pcr), a linha elástica volta.
    /// </summary>
    [Theory]
    [InlineData(0.0008)]
    [InlineData(0.002)]
    public void Compressao_desprezivel_fica_com_a_cubica_dentro_de_0_1_porcento(double ratio)
    {
        const double l = 6, q = 4;
        var p = ratio * Math.PI * Math.PI * EI / (l * l);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var r = PDeltaAnalysis.Run(model, new LoadCase("q + P").Add(new NodalLoad(b, Fx: -p)).Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q)));

        var u = l / 2 * Math.Sqrt(p / EI);
        var exact = q * EI / p * (1 / Math.Cos(u) - 1);
        Near(exact, r.InternalForcesAt(1, l / 2).My, relative: ratio < 1e-3 ? 1e-3 : 1e-4);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-016 (tirante tracionado com carga transversal), numa barra só: o momento no meio fica no
    /// valor de Timoshenko (Strength of Materials, Part II, 1956, p. 43), 11,498 kip·in, em vez dos 22,5 da 1ª ordem.
    /// </summary>
    [Fact]
    public void Tirante_tracionado_numa_barra_so()
    {
        var mat = new Material("1-016", 30000);
        var sec = Section.Plane("3x3", 9, 6.75);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 300, 0);
        var m = model.AddMember(new Member(1, a, b, sec, mat));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = new LoadCase("q + N").Add(new NodalLoad(b, Fx: 20.25)).Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -0.002));

        var r = PDeltaAnalysis.Run(model, lc);

        Near(11.498, r.InternalForcesAt(1, 150).My, relative: 1e-3);
    }

    /// <summary>
    /// Pilar em balanço (L = 4 m) com força lateral H no topo e compressão P: a 2ª ordem amplia o deslocamento do topo por
    /// cerca de 1/(1 − P/P_cr), P_cr = π²EI/(4L²) (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., art. 1.11).
    /// A 0,3·P_cr (×1,4) nada é dito; a 0,6·P_cr (×2,5) sai PDELTA_PERTO_DA_CRITICA, com o fator de flambagem perto de 1/0,6.
    /// </summary>
    [Theory]
    [InlineData(0.3, false)]
    [InlineData(0.6, true)]
    public void Perto_da_carga_critica_sai_aviso(double ratio, bool warned)
    {
        const double l = 4;
        var critical = Math.PI * Math.PI * EI / (4 * l * l);
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, 5).Select(i => model.AddPlaneNode(i + 1, 0, l * i / 4)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(Frame(i + 1, nodes[i], nodes[i + 1]));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var lc = new LoadCase("P + H").Add(new NodalLoad(nodes[^1], Fx: 1, Fz: -ratio * critical));
        var r = PDeltaAnalysis.Run(model, lc);
        var note = r.Diagnostics.SingleOrDefault(d => d.Code == "PDELTA_PERTO_DA_CRITICA");
        Assert.Equal(warned, note is not null);
        if (note is not null)
        {
            Near(1 / ratio, Convert.ToDouble(note.Arguments.Single(a => a.Name == "fatorCritico").Value), relative: 0.05);
        }
    }
}
