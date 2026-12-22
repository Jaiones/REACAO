using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Barra comprimida travada no meio por dois tirantes frouxos (como a terça com a corrente): sem eles a carga crítica é a
/// do vão inteiro, π²EI/L², e com o travamento é a do meio vão, 4π²EI/L² (Timoshenko e Gere, Theory of Elastic
/// Stability, 2ª ed., seção 2.1). Entre as duas, a P-Delta mantém os tirantes ligados, porque na flambagem um deles
/// estica e trabalha; antes ela parava com "perda de rigidez" no galpão gerado.
/// </summary>
public class PDeltaSlackTieTests
{
    private const double L = 6, E = 2e8, I = 1e-6;

    private static (StructuralModel Model, LoadCase Case) Strut(double p, double slack = 1e-7)
    {
        var model = new StructuralModel();
        var steel = new Material("aço", E, 0, E / 2.6);
        var strut = new Section("barra", 5e-3, 1e-3, I, 1e-6);
        var rod = new Section("redondo 12,7", 1.27e-4, 1.3e-9, 1.3e-9, 2.6e-9);
        var a = model.AddNode(1, 0, 0, 0);
        var m = model.AddNode(2, L / 2, 0, 0);
        var b = model.AddNode(3, L, 0, 0);
        var left = model.AddNode(4, L / 2, -2, 0);
        var right = model.AddNode(5, L / 2, 2, 0);
        model.AddSupport(new Support(a, [true, true, true, true, false, false]));
        model.AddSupport(new Support(b, [false, true, true, false, false, false]));
        model.AddSupport(new Support(m, [false, false, true, false, false, false]));
        model.AddSupport(Support.Fixed(left));
        model.AddSupport(Support.Fixed(right));
        model.AddMember(new Member(1, a, m, strut, steel));
        model.AddMember(new Member(2, m, b, strut, steel));
        var t1 = model.AddMember(new Member(3, left, m, rod, steel) { AxialLimit = AxialLimit.TensionOnly, ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
        var t2 = model.AddMember(new Member(4, m, right, rod, steel) { AxialLimit = AxialLimit.TensionOnly, ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
        var c = model.AddLoadCase(new LoadCase("P"));
        c.Add(new NodalLoad(b, Fx: -p));
        // Esticador apertado demais: os dois tirantes ficam frouxos na 1ª ordem.
        c.Add(new MemberElongation(t1, slack));
        c.Add(new MemberElongation(t2, slack));
        return (model, c);
    }

    [Fact]
    public void Tirantes_frouxos_que_travam_a_flambagem_ficam_ligados()
    {
        var pcr = Math.PI * Math.PI * E * I / (L * L);
        var (model, c) = Strut(2 * pcr);
        var first = LinearStaticAnalysis.Run(model, c);
        Assert.Contains(first.Diagnostics, d => d.Message.Contains("3, 4"));

        var r = PDeltaAnalysis.Run(model, c);
        var note = Assert.Single(r.Diagnostics, d => d.Code == "PDELTA_TIRANTES_MANTIDOS");
        Assert.Contains("3, 4", note.Message);
        Assert.InRange(Math.Abs(r.AxialForceAt(3, 1)), 0, 0.01); // só a folga do esticador: E·A·1e-7/2 m ≈ 1,3 N
        Near(-2 * pcr, r.AxialForceAt(1, L / 4), relative: 1e-6);
    }

    /// <summary>
    /// Com 1 mm de folga nos tirantes, mantê-los ligados os deixaria empurrando (encurtamento acima de 5·10⁻⁵): a barra
    /// fica sem travamento acima da crítica do vão inteiro e a perda de rigidez continua acusada.
    /// </summary>
    [Fact]
    public void Tirante_muito_frouxo_nao_segura_a_flambagem()
    {
        var pcr = Math.PI * Math.PI * E * I / (L * L);
        var (model, c) = Strut(2 * pcr, slack: 1e-3);
        var e = Assert.Throws<InvalidOperationException>(() => PDeltaAnalysis.Run(model, c));
        Assert.Equal("PDELTA_PERDA_DE_RIGIDEZ_ESTADO", DiagnosticExceptions.GetDiagnostic(e).Code);
    }
}
