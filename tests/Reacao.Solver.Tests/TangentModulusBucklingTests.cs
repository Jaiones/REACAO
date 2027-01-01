using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Carga crítica pelo módulo tangente contra a curva de coluna do CRC, fechada para a coluna birrotulada:
/// P_cr = P_e até P_e = P_y/2 e P_cr = P_y·(1 − P_y/(4·P_e)) acima, que sai de P = τ(P/P_y)·P_e com
/// τ = 4·(P/P_y)·(1 − P/P_y) (McGuire, Gallagher e Ziemian, Matrix Structural Analysis, 2ª ed., 2000, cap. 10;
/// AISC 360-16, C2.3, τ_b).
/// </summary>
public class TangentModulusBucklingTests
{
    private const double E = 200e6, Fy = 250e3, A = 0.01, L = 4.0;

    private static (StructuralModel Model, LoadCase Case) Column(double inertia, bool withFy = true)
    {
        var model = new StructuralModel();
        var steel = new Material("Aço", E, 0, 77e6) { Fy = withFy ? Fy : null };
        var section = new Section("Coluna", A, inertia, inertia, 2 * inertia);
        const int parts = 8;
        var nodes = Enumerable.Range(0, parts + 1).Select(i => model.AddNode(i + 1, 0, 0, L * i / parts)).ToArray();
        for (var i = 0; i < parts; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, steel));
        }

        model.AddSupport(new Support(nodes[0], [true, true, true, false, false, true]));
        model.AddSupport(new Support(nodes[^1], [true, true, false, false, false, false]));
        return (model, model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -100))));
    }

    private static double Euler(double inertia) => Math.PI * Math.PI * E * inertia / (L * L);

    [Theory]
    [InlineData(1.5)] // P_e = 1,5·P_y: P_cr = P_y·(1 − 1/6)
    [InlineData(3.0)] // P_e = 3·P_y: P_cr = P_y·(1 − 1/12)
    public void Coluna_robusta_segue_a_curva_do_CRC(double eulerOverYield)
    {
        var py = Fy * A;
        var inertia = eulerOverYield * py * L * L / (Math.PI * Math.PI * E);
        var (model, loadCase) = Column(inertia);
        var result = TangentModulusBuckling.Run(model, loadCase);
        var expected = py * (1 - 1 / (4 * eulerOverYield)) / 100;
        Assert.Equal(expected, result.Factor, expected * 2e-3);
        Assert.True(result.ElasticFactor > result.Factor);
        Assert.Equal(4 * (100 * result.Factor / py) * (1 - 100 * result.Factor / py), result.Tau[1], 1e-3);
    }

    [Fact]
    public void Coluna_esbelta_fica_na_carga_de_Euler()
    {
        var py = Fy * A;
        var inertia = 0.4 * py * L * L / (Math.PI * Math.PI * E);
        var (model, loadCase) = Column(inertia);
        var result = TangentModulusBuckling.Run(model, loadCase);
        Assert.Equal(Euler(inertia) / 100, result.Factor, Euler(inertia) / 100 * 2e-3);
        Assert.Equal(result.ElasticFactor, result.Factor);
        Assert.Equal(1.0, result.Tau[1]);
    }

    [Fact]
    public void Sem_fy_fica_elastica_e_avisa()
    {
        var py = Fy * A;
        var (model, loadCase) = Column(1.5 * py * L * L / (Math.PI * Math.PI * E), withFy: false);
        var result = TangentModulusBuckling.Run(model, loadCase);
        Assert.Equal(result.ElasticFactor, result.Factor);
        Assert.Contains(result.Diagnostics, d => d.Code == "MODULO_TANGENTE_SEM_FY");
    }
}
